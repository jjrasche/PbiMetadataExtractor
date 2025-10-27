using System.IO.Compression;
using System.Text.Json;

namespace PbiAnalyzer.Services;

public class PbixExtractor
{
    private readonly PowerBiRestClient _restClient;
    private const string TEMP_DIR = "temp_pbix";

    public PbixExtractor(PowerBiRestClient restClient)
    {
        _restClient = restClient;
    }

    /// <summary>
    /// Downloads PBIX file and extracts the Layout JSON
    /// </summary>
    public async Task<(object? Layout, bool Success, List<string> Errors)> ExtractLayoutAsync(
        string workspaceId, 
        string reportId, 
        string reportName)
    {
        var errors = new List<string>();
        object? layout = null;
        
        try
        {
            Console.WriteLine($"      Downloading PBIX...");
            
            // Download PBIX file
            var pbixBytes = await _restClient.ExportReportAsPbixAsync(workspaceId, reportId);
            if (pbixBytes == null)
            {
                errors.Add("Failed to export PBIX - may lack permissions or report uses live connection");
                return (null, false, errors);
            }

            Console.WriteLine($"      Downloaded {pbixBytes.Length / 1024}KB");
            
            // Create temp directory for this extraction
            var extractPath = Path.Combine(TEMP_DIR, Guid.NewGuid().ToString());
            Directory.CreateDirectory(extractPath);

            try
            {
                // Save and extract PBIX (it's just a ZIP file)
                var pbixPath = Path.Combine(extractPath, $"{reportName}.pbix");
                await File.WriteAllBytesAsync(pbixPath, pbixBytes);
                
                Console.WriteLine($"      Extracting Layout JSON...");
                ZipFile.ExtractToDirectory(pbixPath, extractPath);
                
                // Look for Layout file
                var layoutPath = Path.Combine(extractPath, "Report", "Layout");
                if (File.Exists(layoutPath))
                {
                    var layoutJson = await File.ReadAllTextAsync(layoutPath);
                    layout = JsonSerializer.Deserialize<object>(layoutJson);
                    Console.WriteLine($"      ✓ Extracted Layout JSON");
                }
                else
                {
                    errors.Add("Layout file not found in PBIX - report may be in older format");
                }
            }
            finally
            {
                // Cleanup temp files
                try
                {
                    Directory.Delete(extractPath, true);
                }
                catch
                {
                    // Ignore cleanup errors
                }
            }

            return (layout, layout != null, errors);
        }
        catch (Exception ex)
        {
            errors.Add($"PBIX extraction failed: {ex.Message}");
            return (null, false, errors);
        }
    }

    /// <summary>
    /// Cleanup temp directory on disposal
    /// </summary>
    public static void CleanupTempDirectory()
    {
        try
        {
            if (Directory.Exists(TEMP_DIR))
            {
                Directory.Delete(TEMP_DIR, true);
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }
}