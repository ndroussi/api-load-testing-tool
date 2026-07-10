using System.Net.Http.Headers;
using Accellware.ApiLoadTest.Configuration;

namespace Accellware.ApiLoadTest.Engine;

public static class HeaderShiftService
{
    private static readonly string[] UserAgents =
    [
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/123.0.0.0 Safari/537.36",
        "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/123.0.0.0 Safari/537.36",
        "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/123.0.0.0 Safari/537.36",
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:124.0) Gecko/20100101 Firefox/124.0",
        "Mozilla/5.0 (Macintosh; Intel Mac OS X 10.15; rv:124.0) Gecko/20100101 Firefox/124.0",
        "Mozilla/5.0 (X11; Linux i686; rv:124.0) Gecko/20100101 Firefox/124.0",
        "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.4 Safari/605.1.15",
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/123.0.0.0 Safari/537.36 Edg/123.0.0.0",
        "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/123.0.0.0 Safari/537.36 Edg/123.0.0.0",
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/122.0.0.0 Safari/537.36 OPR/108.0.0.0",
        "Mozilla/5.0 (iPhone; CPU iPhone OS 17_4 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.4 Mobile/15E148 Safari/604.1",
        "Mozilla/5.0 (iPad; CPU OS 17_4 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.4 Mobile/15E148 Safari/604.1",
        "Mozilla/5.0 (Linux; Android 14; SM-S918B) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/123.0.6312.80 Mobile Safari/537.36",
        "Mozilla/5.0 (Linux; Android 14; Pixel 8 Pro) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/123.0.6312.80 Mobile Safari/537.36"
    ];

    public static string GetRandomUserAgent(Random? random = null)
    {
        random ??= Random.Shared;
        return UserAgents[random.Next(UserAgents.Length)];
    }

    public static string GetRandomIpAddress(Random? random = null)
    {
        random ??= Random.Shared;
        while (true)
        {
            int octet1 = random.Next(1, 224);
            if (octet1 == 127 || octet1 == 10) continue;

            int octet2 = random.Next(0, 256);
            if (octet1 == 172 && octet2 >= 16 && octet2 <= 31) continue;
            if (octet1 == 192 && octet2 == 168) continue;

            int octet3 = random.Next(0, 256);
            int octet4 = random.Next(1, 255);
            return $"{octet1}.{octet2}.{octet3}.{octet4}";
        }
    }

    public static void ApplyShiftHeaders(HttpRequestMessage request, LoadTestConfig? config = null, Random? random = null)
    {
        if (config is not null && !config.ShiftHeaders) return;

        bool randomizeUserAgent = config?.RandomizeUserAgent ?? true;
        bool randomizeXForwardedFor = config?.RandomizeXForwardedFor ?? true;

        random ??= Random.Shared;

        if (randomizeUserAgent)
        {
            if (request.Headers.Contains("User-Agent"))
            {
                request.Headers.Remove("User-Agent");
            }
            request.Headers.TryAddWithoutValidation("User-Agent", GetRandomUserAgent(random));
        }

        if (randomizeXForwardedFor)
        {
            if (request.Headers.Contains("X-Forwarded-For"))
            {
                request.Headers.Remove("X-Forwarded-For");
            }
            if (request.Headers.Contains("X-Real-IP"))
            {
                request.Headers.Remove("X-Real-IP");
            }
            string ip = GetRandomIpAddress(random);
            request.Headers.TryAddWithoutValidation("X-Forwarded-For", ip);
            request.Headers.TryAddWithoutValidation("X-Real-IP", ip);
        }
    }
}
