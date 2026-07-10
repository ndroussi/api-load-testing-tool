using System.Text.Json;
using Scriban;
using Accellware.ApiLoadTest.Models;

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
        if (File.Exists(rawMetricsPath))
        {
            if (File.Exists(newRawMetricsPath)) File.Delete(newRawMetricsPath);
            File.Move(rawMetricsPath, newRawMetricsPath);
        }

        // 3. Render DashboardTemplate.html
        string templatePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Reporting", "Templates", "DashboardTemplate.html");
        
        // If template doesn't exist in bin, fallback to source directory for testing
        if (!File.Exists(templatePath))
        {
            templatePath = Path.Combine(Directory.GetCurrentDirectory(), "Reporting", "Templates", "DashboardTemplate.html");
        }

        if (File.Exists(templatePath))
        {
            string templateContent = await File.ReadAllTextAsync(templatePath, ct).ConfigureAwait(false);
            var template = Template.Parse(templateContent);
            
            if (template.HasErrors)
            {
                Console.WriteLine("[ERROR] Scriban template parsing failed:");
                foreach (var error in template.Messages)
                {
                    Console.WriteLine($" -> {error}");
                }
            }
            else
            {
                string renderedHtml = await template.RenderAsync(new { summary = report }).ConfigureAwait(false);
                string htmlPath = Path.Combine(outputDir, "load-test-report.html");
                await File.WriteAllTextAsync(htmlPath, renderedHtml, ct).ConfigureAwait(false);
            }
        }
        else
        {
            Console.WriteLine($"[WARN] DashboardTemplate.html not found at {templatePath}");
        }
    }
}
