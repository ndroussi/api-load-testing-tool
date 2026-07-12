using System.Text.Json;
using Scriban;
using Accellware.ApiLoadTest.Models;
using Accellware.ApiLoadTest.Infrastructure;

namespace Accellware.ApiLoadTest.Reporting;

public static class ArtifactExporterService
{
    public static async Task ExportAllArtifactsAsync(LoadTestSummaryReport report, string rawMetricsPath, string outputDir, CancellationToken ct)
    {
        Directory.CreateDirectory(outputDir);

        // 1. Export summary.json
        string summaryJsonPath = Path.Combine(outputDir, "summary.json");
        var jsonOptions = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        string summaryJson = JsonSerializer.Serialize(report, jsonOptions);
        await File.WriteAllTextAsync(summaryJsonPath, summaryJson, ct).ConfigureAwait(false);

        // Export error-samples.json
        if (report.ErrorSamples is not null && report.ErrorSamples.Count > 0)
        {
            string errorSamplesPath = Path.Combine(outputDir, "error-samples.json");
            string errorSamplesJson = JsonSerializer.Serialize(report.ErrorSamples, jsonOptions);
            await File.WriteAllTextAsync(errorSamplesPath, errorSamplesJson, ct).ConfigureAwait(false);
        }

        // 2. Move raw-metrics.jsonl
        string newRawMetricsPath = Path.Combine(outputDir, "raw-metrics.jsonl");
        if (File.Exists(rawMetricsPath) && !string.Equals(Path.GetFullPath(rawMetricsPath), Path.GetFullPath(newRawMetricsPath), StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(newRawMetricsPath)) File.Delete(newRawMetricsPath);
            File.Move(rawMetricsPath, newRawMetricsPath);
        }

        // 2.5 Flush and move/copy raw execution log and application diagnostic log
        await TestLogger.CompleteAndDrainAsync().ConfigureAwait(false);
        string newRawLogPath = Path.Combine(outputDir, report.Metadata.RawLogPath);
        if (!string.IsNullOrEmpty(TestLogger.LogFilePath) && File.Exists(TestLogger.LogFilePath))
        {
            if (File.Exists(newRawLogPath)) File.Delete(newRawLogPath);
            try
            {
                File.Copy(TestLogger.LogFilePath, newRawLogPath, overwrite: true);
                string execLogPath = Path.Combine(outputDir, "execution.log");
                File.Copy(TestLogger.LogFilePath, execLogPath, overwrite: true);
            }
            catch (Exception ex)
            {
                TestLogger.LogWarning($"Failed to copy raw log file to output directory: {ex.Message}");
            }
        }

        string newAppLogPath = Path.Combine(outputDir, report.Metadata.AppLogPath);
        if (!string.IsNullOrEmpty(TestLogger.AppLogFilePath) && File.Exists(TestLogger.AppLogFilePath))
        {
            if (File.Exists(newAppLogPath)) File.Delete(newAppLogPath);
            try
            {
                File.Copy(TestLogger.AppLogFilePath, newAppLogPath, overwrite: true);
            }
            catch (Exception ex)
            {
                TestLogger.LogWarning($"Failed to copy app log file to output directory: {ex.Message}");
            }
        }

        // 3. Render DashboardTemplate.html
        string templatePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Reporting", "Templates", "DashboardTemplate.html");
        
        // Fallbacks for test/scratch runners or when running from non-standard directories
        if (!File.Exists(templatePath))
        {
            templatePath = Path.Combine(Directory.GetCurrentDirectory(), "Reporting", "Templates", "DashboardTemplate.html");
        }
        if (!File.Exists(templatePath))
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Reporting", "Templates", "DashboardTemplate.html")) && !File.Exists(Path.Combine(dir.FullName, "src", "Reporting", "Templates", "DashboardTemplate.html")))
            {
                dir = dir.Parent;
            }
            if (dir != null)
            {
                var candidate1 = Path.Combine(dir.FullName, "Reporting", "Templates", "DashboardTemplate.html");
                var candidate2 = Path.Combine(dir.FullName, "src", "Reporting", "Templates", "DashboardTemplate.html");
                templatePath = File.Exists(candidate1) ? candidate1 : candidate2;
            }
        }

        if (File.Exists(templatePath))
        {
            string templateContent = await File.ReadAllTextAsync(templatePath, ct).ConfigureAwait(false);
            var template = Template.Parse(templateContent);
            
            if (template.HasErrors)
            {
                TestLogger.LogError("[ERROR] Scriban template parsing failed:");
                foreach (var error in template.Messages)
                {
                    TestLogger.LogError($" -> {error}");
                }
            }
            else
            {
                try
                {
                    // Disable Scriban loop limit (default 1000) and string length limit (default 1MB) so large error-sample or timeseries lists don't truncate rendering
                    var context = new TemplateContext { LoopLimit = 0, LimitToString = 0 };
                    var scriptObject = new Scriban.Runtime.ScriptObject();
                    scriptObject.Add("summary", report);
                    context.PushGlobal(scriptObject);

                    string renderedHtml = await template.RenderAsync(context).ConfigureAwait(false);
                    string htmlPath = Path.Combine(outputDir, "load-test-report.html");
                    await File.WriteAllTextAsync(htmlPath, renderedHtml, ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    TestLogger.LogAppException("Failed to render HTML report via Scriban template", ex);
                }
            }
        }
        else
        {
            TestLogger.LogWarning($"DashboardTemplate.html not found at {templatePath}");
        }
    }
}
