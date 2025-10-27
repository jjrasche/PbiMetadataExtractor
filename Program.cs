using Microsoft.Identity.Client;
using System.Text.Json;
using PbiAnalyzer.Models;
using PbiAnalyzer.Services;

namespace PbiAnalyzer;

class Program
{
    // ============================================================================
    // CONFIGURATION
    // ============================================================================
    
    private const string WORKSPACE_NAME = "PC Team";
    private const string OUTPUT_DIR = "output";
    
    // Azure AD - using default Power BI client ID for interactive auth
    private const string TENANT_ID = "ff878c8b-c268-40b6-acc5-8b53ae363edc";
    private const string CLIENT_ID = "ea0616ba-638b-4df5-95b9-636659ae5121";
    
    // Need both XMLA and REST API scopes
    private static readonly string[] SCOPES = 
    { 
        "https://analysis.windows.net/powerbi/api/.default"
    };

    // ============================================================================
    // MAIN ENTRY POINT
    // ============================================================================
    
    static async Task Main(string[] args)
    {
        // Suppress ADOMD verbose logging
        System.Diagnostics.Trace.Listeners.Clear();
        
        Console.WriteLine("============================================================");
        Console.WriteLine("Power BI Workspace Analyzer");
        Console.WriteLine("For LLM-based pattern analysis and standards compliance");
        Console.WriteLine("============================================================\n");

        try
        {
            // Step 1: Authenticate
            Console.WriteLine("1. Authenticating...");
            var accessToken = await GetAccessTokenAsync();
            Console.WriteLine("  ✓ Authentication successful\n");

            // Step 2: Get workspace and datasets
            Console.WriteLine("2. Discovering workspace and datasets...");
            var restClient = new PowerBiRestClient(accessToken);
            
            var workspaceId = await restClient.GetWorkspaceIdByNameAsync(WORKSPACE_NAME);
            Console.WriteLine($"  ✓ Found workspace: {WORKSPACE_NAME} ({workspaceId})");
            
            var datasets = await restClient.GetDatasetsInWorkspaceAsync(workspaceId);
            Console.WriteLine($"  ✓ Found {datasets.Count} datasets\n");

            // Step 3: Process each dataset
            Directory.CreateDirectory(OUTPUT_DIR);
            
            foreach (var dataset in datasets)
            {
                Console.WriteLine($"Processing dataset: {dataset.Name}");
                Console.WriteLine("───────────────────────────────────────────────────────────");
                
                var analysis = new DatasetAnalysis
                {
                    Metadata = new AnalysisMetadata
                    {
                        DatasetName = dataset.Name,
                        DatasetId = dataset.Id,
                        WorkspaceName = WORKSPACE_NAME,
                        WorkspaceId = workspaceId,
                        ExtractedAt = DateTime.UtcNow,
                        ExtractionSuccess = true
                    }
                };

                try
                {
                    // Extract DMV data
                    Console.WriteLine("  Extracting DMV data via XMLA endpoint...");
                    var dmvData = DmvExtractor.ExtractAll(WORKSPACE_NAME, dataset.Name, accessToken);
                    
                    analysis.DmvData = new DmvData
                    {
                        Measures = dmvData["measures"],
                        Tables = dmvData["tables"],
                        Columns = dmvData["columns"],
                        Relationships = dmvData["relationships"],
                        Hierarchies = dmvData["hierarchies"],
                        Partitions = dmvData["partitions"],
                        Roles = dmvData["roles"]
                    };
                    
                    Console.WriteLine("  ✓ DMV extraction complete\n");

                    // Get reports using this dataset
                    Console.WriteLine("  Finding reports for this dataset...");
                    var allReports = await restClient.GetReportsInWorkspaceAsync(workspaceId);
                    var datasetReports = allReports.Where(r => r.DatasetId == dataset.Id).ToList();
                    Console.WriteLine($"  ✓ Found {datasetReports.Count} reports\n");

                    // Initialize PBIX extractor
                    var pbixExtractor = new PbixExtractor(restClient);

                    // Get report definitions
                    foreach (var report in datasetReports)
                    {
                        Console.WriteLine($"    Extracting report: {report.Name}");
                        
                        var reportDef = new ReportDefinition
                        {
                            ReportId = report.Id,
                            ReportName = report.Name,
                            ReportType = report.ReportType,
                            WebUrl = report.WebUrl
                        };

                        // Get report pages/definition
                        var pages = await restClient.GetReportDefinitionAsync(workspaceId, report.Id);
                        if (pages != null)
                        {
                            reportDef.Pages = pages;
                            Console.WriteLine($"      ✓ Extracted page metadata");
                        }
                        else
                        {
                            Console.WriteLine($"      ! No page data available");
                        }

                        // Extract PBIX Layout
                        reportDef.PbixExportAttempted = true;
                        var (layout, success, errors) = await pbixExtractor.ExtractLayoutAsync(
                            workspaceId, report.Id, report.Name);
                        
                        reportDef.Layout = layout;
                        reportDef.PbixExportSuccess = success;
                        reportDef.ExportErrors = errors;

                        if (success)
                        {
                            Console.WriteLine($"      ✓ Extracted Layout JSON from PBIX");
                        }
                        else
                        {
                            Console.WriteLine($"      ! PBIX export failed: {string.Join(", ", errors)}");
                        }
                        
                        analysis.Reports.Add(reportDef);
                    }

                    // Get refresh history
                    Console.WriteLine("\n  Getting refresh history...");
                    analysis.RefreshHistory = await restClient.GetRefreshHistoryAsync(workspaceId, dataset.Id);
                    if (analysis.RefreshHistory != null)
                        Console.WriteLine("  ✓ Refresh history retrieved");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"  ✗ Error: {ex.Message}");
                    analysis.Metadata.ExtractionSuccess = false;
                    analysis.Metadata.Errors.Add(ex.Message);
                }

                // Save to JSON file
                var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                var safeDatasetName = string.Join("_", dataset.Name.Split(Path.GetInvalidFileNameChars()));
                var filename = $"{safeDatasetName}_{timestamp}.json";
                var filepath = Path.Combine(OUTPUT_DIR, filename);
                
                var json = JsonSerializer.Serialize(analysis, new JsonSerializerOptions 
                { 
                    WriteIndented = true,
                    DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never
                });
                
                File.WriteAllText(filepath, json);
                Console.WriteLine($"\n  ✓ Saved to: {filename}");
                Console.WriteLine();
            }

            // Cleanup temp files
            PbixExtractor.CleanupTempDirectory();

            Console.WriteLine("============================================================");
            Console.WriteLine($"✓ Analysis complete! Processed {datasets.Count} datasets");
            Console.WriteLine($"Output saved to: {OUTPUT_DIR}/");
            Console.WriteLine("============================================================");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"\n✗ Fatal Error: {ex.Message}");
            Console.WriteLine($"Stack trace: {ex.StackTrace}");
            Environment.Exit(1);
        }
    }

    // ============================================================================
    // AUTHENTICATION
    // ============================================================================
    
    private static async Task<string> GetAccessTokenAsync()
    {
        var app = PublicClientApplicationBuilder
            .Create(CLIENT_ID)
            .WithAuthority(AzureCloudInstance.AzurePublic, TENANT_ID)
            .WithRedirectUri("http://localhost")
            .Build();

        AuthenticationResult result;
        
        try
        {
            // Try silent auth first
            var accounts = await app.GetAccountsAsync();
            result = await app.AcquireTokenSilent(SCOPES, accounts.FirstOrDefault())
                              .ExecuteAsync();
        }
        catch (MsalUiRequiredException)
        {
            // Fall back to interactive auth
            result = await app.AcquireTokenInteractive(SCOPES)
                              .ExecuteAsync();
        }

        return result.AccessToken;
    }
}