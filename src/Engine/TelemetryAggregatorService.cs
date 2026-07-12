using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using Accellware.ApiLoadTest.Models;

namespace Accellware.ApiLoadTest.Engine;

public sealed class TelemetryAggregatorService
{
    private readonly Channel<RequestTelemetryRecord> _channel;
    private readonly Queue<RequestTelemetryRecord> _rollingWindow = new();
    private readonly ConcurrentQueue<ErrorSampleRecord> _errorSamples = new();
    private readonly object _metricsLock = new();
    private readonly long[] _histogramBuckets = new long[2048];
    private readonly Dictionary<string, EndpointStatsBucket> _endpointBuckets = new();
    private readonly Dictionary<long, TimeSeriesStatsBucket> _timeSeriesBuckets = new();

    public double ErrorSampleRatePercent { get; set; } = 0.5;
    private long _totalErrorSamples;

    private long _totalRequests;
    private long _total2xx;
    private long _total4xx;
    private long _total5xx;
    private long _totalTimeouts;
    private double _sumLatencyMs;
    private double _sumDnsMs;
    private double _sumConnectMs;
    private double _sumTlsMs;
    private double _sumTtfbMs;
    private double _sumDownloadMs;
    private double _maxLatencyMs;

    private Task? _processingTask;

    public TelemetryAggregatorService()
    {
        // Enforce memory bounding NFR-2 per tech-decisions.md Section 2.1
        _channel = Channel.CreateBounded<RequestTelemetryRecord>(new BoundedChannelOptions(50_000)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait
        });
    }

    public void Enqueue(RequestTelemetryRecord record)
    {
        _channel.Writer.TryWrite(record);
    }

    public bool ShouldSampleError()
    {
        if (ErrorSampleRatePercent <= 0) return false;
        if (ErrorSampleRatePercent >= 100.0) return true;
        return Random.Shared.NextDouble() * 100.0 <= ErrorSampleRatePercent;
    }

    public void EnqueueErrorSample(ErrorSampleRecord sample)
    {
        if (_errorSamples.Count < 50_000)
        {
            _errorSamples.Enqueue(sample);
            Interlocked.Increment(ref _totalErrorSamples);
        }
    }

    public List<ErrorSampleRecord> GetErrorSamples()
    {
        return _errorSamples.ToList();
    }

    public Task StartProcessingAsync(string outputLogFilePath, CancellationToken ct = default)
    {
        _processingTask = ProcessLoopAsync(outputLogFilePath, ct);
        return _processingTask;
    }

    private async Task ProcessLoopAsync(string outputLogFilePath, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(outputLogFilePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await using var fileStream = new FileStream(outputLogFilePath, FileMode.Create, FileAccess.Write, FileShare.Read, 65536, FileOptions.Asynchronous);
        await using var writer = new Utf8JsonWriter(fileStream, new JsonWriterOptions { Indented = false });

        int unflushCount = 0;
        long lastFlushTimestamp = Stopwatch.GetTimestamp();

        try
        {
            await foreach (var record in _channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                lock (_metricsLock)
                {
                    long nowEpoch = record.TimestampEpochMs;
                    _rollingWindow.Enqueue(record);

                    while (_rollingWindow.Count > 0 && nowEpoch - _rollingWindow.Peek().TimestampEpochMs > 10_000)
                    {
                        _rollingWindow.Dequeue();
                    }

                    bool is2xx = record.IsSuccess && record.StatusCode is >= 200 and < 300;
                    _totalRequests++;
                    if (is2xx) _total2xx++;
                    else if (record.StatusCode is >= 400 and < 500) _total4xx++;
                    else if (record.StatusCode is >= 500 and < 600) _total5xx++;
                    else if (record.StatusCode == 504) _totalTimeouts++;
                    else if (!record.IsSuccess) _total5xx++;

                    if (is2xx)
                    {
                        _sumLatencyMs += record.TotalMs;
                        _sumDnsMs += record.DnsMs;
                        _sumConnectMs += record.ConnectMs;
                        _sumTlsMs += record.TlsMs;
                        _sumTtfbMs += record.TtfbMs;
                        _sumDownloadMs += record.DownloadMs;
                        if (record.TotalMs > _maxLatencyMs) _maxLatencyMs = record.TotalMs;
                    }

                    string epKey = $"{record.HttpMethod} {record.EndpointPath}";
                    if (!_endpointBuckets.TryGetValue(epKey, out var epBucket))
                    {
                        epBucket = new EndpointStatsBucket { Method = record.HttpMethod, Endpoint = record.EndpointPath };
                        _endpointBuckets[epKey] = epBucket;
                    }
                    epBucket.RequestCount++;
                    if (is2xx)
                    {
                        epBucket.SuccessCount++;
                        epBucket.SumTtfbMs += record.TtfbMs;
                        epBucket.LatencyBuckets[GetBucketIndex(record.TotalMs)]++;
                    }
                    else
                    {
                        epBucket.ErrorCount++;
                    }

                    long sec = record.TimestampEpochMs / 1000;
                    if (!_timeSeriesBuckets.TryGetValue(sec, out var tsBucket))
                    {
                        tsBucket = new TimeSeriesStatsBucket { TimestampSec = sec };
                        _timeSeriesBuckets[sec] = tsBucket;
                    }
                    tsBucket.RequestCount++;
                    if (!tsBucket.StatusCodes.TryGetValue(record.StatusCode, out var scCount)) scCount = 0;
                    tsBucket.StatusCodes[record.StatusCode] = scCount + 1;

                    if (is2xx)
                    {
                        tsBucket.SuccessCount++;
                        tsBucket.LatencyBuckets[GetBucketIndex(record.TotalMs)]++;
                    }
                    else
                    {
                        tsBucket.ErrorCount++;
                    }
                }

                writer.WriteStartObject();
                writer.WriteNumber("t", record.TimestampEpochMs);
                writer.WriteString("m", record.HttpMethod);
                writer.WriteString("u", record.EndpointPath);
                writer.WriteNumber("s", record.StatusCode);
                bool record2xx = record.IsSuccess && record.StatusCode is >= 200 and < 300;
                writer.WriteNumber("tot", Math.Round(record2xx ? record.TotalMs : 0, 2));
                writer.WriteNumber("dns", Math.Round(record2xx ? record.DnsMs : 0, 2));
                writer.WriteNumber("conn", Math.Round(record2xx ? record.ConnectMs : 0, 2));
                writer.WriteNumber("tls", Math.Round(record2xx ? record.TlsMs : 0, 2));
                writer.WriteNumber("ttfb", Math.Round(record2xx ? record.TtfbMs : 0, 2));
                writer.WriteNumber("dl", Math.Round(record2xx ? record.DownloadMs : 0, 2));
                writer.WriteEndObject();
                await writer.FlushAsync(ct).ConfigureAwait(false);
                await fileStream.WriteAsync("\n"u8.ToArray(), ct).ConfigureAwait(false);
                writer.Reset(fileStream);

                unflushCount++;
                long nowTicks = Stopwatch.GetTimestamp();
                if (unflushCount >= 1000 || Stopwatch.GetElapsedTime(lastFlushTimestamp, nowTicks).TotalSeconds >= 5.0)
                {
                    await fileStream.FlushAsync(ct).ConfigureAwait(false);
                    unflushCount = 0;
                    lastFlushTimestamp = nowTicks;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected during cancellation
        }
        finally
        {
            await writer.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            await fileStream.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    public LiveMetricsSummary GetLiveSnapshot()
    {
        lock (_metricsLock)
        {
            long nowEpoch = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            while (_rollingWindow.Count > 0 && nowEpoch - _rollingWindow.Peek().TimestampEpochMs > 10_000)
            {
                _rollingWindow.Dequeue();
            }

            long reqCount = _rollingWindow.Count;
            double currentRps = 0;
            double p50 = 0, p90 = 0, p95 = 0, p99 = 0;

            if (reqCount > 0)
            {
                long oldestEpoch = _rollingWindow.Peek().TimestampEpochMs;
                double windowSeconds = Math.Max(1.0, (nowEpoch - oldestEpoch) / 1000.0);
                currentRps = reqCount / windowSeconds;

                long window2xxCount = 0;
                Array.Clear(_histogramBuckets, 0, _histogramBuckets.Length);

                foreach (var rec in _rollingWindow)
                {
                    if (rec.IsSuccess && rec.StatusCode is >= 200 and < 300)
                    {
                        int idx = GetBucketIndex(rec.TotalMs);
                        _histogramBuckets[idx]++;
                        window2xxCount++;
                    }
                }

                p50 = GetPercentileFromHistogram(_histogramBuckets, window2xxCount, 0.50);
                p90 = GetPercentileFromHistogram(_histogramBuckets, window2xxCount, 0.90);
                p95 = GetPercentileFromHistogram(_histogramBuckets, window2xxCount, 0.95);
                p99 = GetPercentileFromHistogram(_histogramBuckets, window2xxCount, 0.99);
            }

            double avgLat = _total2xx > 0 ? _sumLatencyMs / _total2xx : 0;
            double avgDns = _total2xx > 0 ? _sumDnsMs / _total2xx : 0;
            double avgConn = _total2xx > 0 ? _sumConnectMs / _total2xx : 0;
            double avgTls = _total2xx > 0 ? _sumTlsMs / _total2xx : 0;
            double avgTtfb = _total2xx > 0 ? _sumTtfbMs / _total2xx : 0;
            double avgDl = _total2xx > 0 ? _sumDownloadMs / _total2xx : 0;

            return new LiveMetricsSummary
            {
                TotalRequests = _totalRequests,
                TotalSuccess2xx = _total2xx,
                TotalErrors4xx = _total4xx,
                TotalErrors5xx = _total5xx,
                TotalTimeouts = _totalTimeouts,
                TotalErrorSamples = Interlocked.Read(ref _totalErrorSamples),
                CurrentRps = Math.Round(currentRps, 2),
                AvgLatencyMs = Math.Round(avgLat, 2),
                P50LatencyMs = Math.Round(p50, 2),
                P90LatencyMs = Math.Round(p90, 2),
                P95LatencyMs = Math.Round(p95, 2),
                P99LatencyMs = Math.Round(p99, 2),
                MaxLatencyMs = Math.Round(_maxLatencyMs, 2),
                AvgDnsMs = Math.Round(avgDns, 2),
                AvgConnectMs = Math.Round(avgConn, 2),
                AvgTlsMs = Math.Round(avgTls, 2),
                AvgTtfbMs = Math.Round(avgTtfb, 2),
                AvgDownloadMs = Math.Round(avgDl, 2)
            };
        }
    }

    public async Task CompleteAndDrainAsync()
    {
        _channel.Writer.TryComplete();
        if (_processingTask is not null)
        {
            try
            {
                await _processingTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    public List<EndpointBreakdownRecord> GetEndpointBreakdowns()
    {
        lock (_metricsLock)
        {
            var result = new List<EndpointBreakdownRecord>();
            foreach (var ep in _endpointBuckets.Values)
            {
                double p95 = GetPercentileFromHistogram(ep.LatencyBuckets, ep.SuccessCount, 0.95);
                double avgTtfb = ep.SuccessCount > 0 ? ep.SumTtfbMs / ep.SuccessCount : 0;
                result.Add(new EndpointBreakdownRecord(
                    ep.Method,
                    ep.Endpoint,
                    ep.RequestCount,
                    ep.SuccessCount,
                    ep.ErrorCount,
                    Math.Round(p95, 2),
                    Math.Round(avgTtfb, 2)
                ));
            }
            return result.OrderByDescending(r => r.RequestCount).ToList();
        }
    }

    public List<TimeSeriesDataPoint> GetTimeSeries()
    {
        lock (_metricsLock)
        {
            var result = new List<TimeSeriesDataPoint>();
            foreach (var ts in _timeSeriesBuckets.Values.OrderBy(b => b.TimestampSec))
            {
                double p50 = GetPercentileFromHistogram(ts.LatencyBuckets, ts.SuccessCount, 0.50);
                double p95 = GetPercentileFromHistogram(ts.LatencyBuckets, ts.SuccessCount, 0.95);
                double p99 = GetPercentileFromHistogram(ts.LatencyBuckets, ts.SuccessCount, 0.99);
                result.Add(new TimeSeriesDataPoint(
                    ts.TimestampSec,
                    ts.RequestCount,
                    0,
                    Math.Round(p50, 2),
                    Math.Round(p95, 2),
                    Math.Round(p99, 2),
                    ts.ErrorCount,
                    ts.RequestCount,
                    new Dictionary<int, long>(ts.StatusCodes)
                ));
            }
            return result;
        }
    }

    private static int GetBucketIndex(double totalMs)
    {
        if (totalMs < 1000)
        {
            return Math.Clamp((int)totalMs, 0, 999);
        }
        if (totalMs < 10000)
        {
            return Math.Clamp(1000 + (int)((totalMs - 1000) / 10), 1000, 1899);
        }
        if (totalMs < 60000)
        {
            return Math.Clamp(1900 + (int)((totalMs - 10000) / 500), 1900, 1999);
        }
        return 2000;
    }

    private static double GetPercentileFromHistogram(long[] buckets, long totalCount, double percentile)
    {
        long targetCount = (long)Math.Ceiling(totalCount * percentile);
        long accumulated = 0;

        for (int i = 0; i < buckets.Length; i++)
        {
            accumulated += buckets[i];
            if (accumulated >= targetCount)
            {
                if (i < 1000) return i;
                if (i < 1900) return 1000 + (i - 1000) * 10;
                if (i < 2000) return 10000 + (i - 1900) * 500;
                return 60000;
            }
        }
        return 0;
    }

    private sealed class EndpointStatsBucket
    {
        public string Method { get; set; } = string.Empty;
        public string Endpoint { get; set; } = string.Empty;
        public long RequestCount;
        public long SuccessCount;
        public long ErrorCount;
        public double SumTtfbMs;
        public readonly long[] LatencyBuckets = new long[2048];
    }

    private sealed class TimeSeriesStatsBucket
    {
        public long TimestampSec;
        public long RequestCount;
        public long SuccessCount;
        public long ErrorCount;
        public readonly Dictionary<int, long> StatusCodes = new();
        public readonly long[] LatencyBuckets = new long[2048];
    }
}
