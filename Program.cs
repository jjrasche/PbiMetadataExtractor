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

    // Option 1: Use specific workspace and report IDs (leave null to process all)
    private const string? WORKSPACE_ID = "6016b42d-b06b-48dc-a66b-f2cc73384125";
    private const string? REPORT_ID = "657708df-84f1-44cd-983e-0b31ee3e799c";

    // Option 2: Use workspace name (ignored if WORKSPACE_ID is set)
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

            string workspaceId;
            string workspaceName;
            if (!string.IsNullOrEmpty(WORKSPACE_ID))
            {
                workspaceId = WORKSPACE_ID;
                workspaceName = await restClient.GetWorkspaceNameByIdAsync(workspaceId);
                Console.WriteLine($"  ✓ Using workspace: {workspaceName} ({workspaceId})");
            }
            else
            {
                workspaceId = await restClient.GetWorkspaceIdByNameAsync(WORKSPACE_NAME);
                workspaceName = WORKSPACE_NAME;
                Console.WriteLine($"  ✓ Found workspace: {workspaceName} ({workspaceId})");
            }

            var datasets = (await restClient.GetDatasetsInWorkspaceAsync(workspaceId));
            Console.WriteLine($"  ✓ Found {datasets.Count} datasets\n");

            // Step 3: Process each dataset
            Directory.CreateDirectory(OUTPUT_DIR);
            
            foreach (var dataset in datasets)
            {
                Console.WriteLine($"Processing dataset: {dataset.Name}");
                Console.WriteLine("────────────────────────────────────────────────────────────");
                
                var analysis = new DatasetAnalysis
                {
                    Metadata = new AnalysisMetadata
                    {
                        DatasetName = dataset.Name,
                        DatasetId = dataset.Id,
                        WorkspaceName = workspaceName,
                        WorkspaceId = workspaceId,
                        ExtractedAt = DateTime.UtcNow,
                        ExtractionSuccess = true
                    }
                };

                try
                {
                    // Extract DMV data
                    Console.WriteLine("  Extracting DMV data via XMLA endpoint...");
                    var dmvData = DmvExtractor.ExtractAll(workspaceName, dataset.Name, accessToken);
                    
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

                    // Build data source summary
                    analysis.DataSources = DmvExtractor.BuildDataSourceSummary(dmvData["partitions"]);

                    Console.WriteLine("  ✓ DMV extraction complete\n");

                    // Get reports using this dataset
                    Console.WriteLine("  Finding reports for this dataset...");
                    var allReports = await restClient.GetReportsInWorkspaceAsync(workspaceId);
                    var datasetReports = allReports.Where(r => r.DatasetId == dataset.Id).ToList();

                    // Filter to specific report if REPORT_ID is set
                    if (!string.IsNullOrEmpty(REPORT_ID))
                    {
                        datasetReports = datasetReports.Where(r => r.Id == REPORT_ID).ToList();
                        if (datasetReports.Count == 0)
                        {
                            Console.WriteLine($"  ! Report ID {REPORT_ID} not found in this dataset, skipping...\n");
                            continue;
                        }
                        Console.WriteLine($"  ✓ Found target report: {datasetReports[0].Name}\n");
                    }
                    else
                    {
                        Console.WriteLine($"  ✓ Found {datasetReports.Count} reports\n");
                    }

                    // Initialize PBIX extractor
                    var pbixExtractor = new PbixExtractor(restClient);

                    // Extract Power Query from first report (M code is at dataset level)
                    if (datasetReports.Count > 0)
                    {
                        var firstReport = datasetReports[0];
                        analysis.PowerQueryData = await pbixExtractor.ExtractPowerQueryAsync(
                            workspaceId, firstReport.Id, firstReport.Name);
                    }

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

                        // Extract PBIX Layout Summary
                        reportDef.PbixExportAttempted = true;
                        var (layoutSummary, success, errors) = await pbixExtractor.ExtractLayoutSummaryAsync(
                            workspaceId, report.Id, report.Name);
                        
                        reportDef.LayoutSummary = layoutSummary;
                        reportDef.PbixExportSuccess = success;
                        reportDef.ExportErrors = errors;

                        if (success)
                        {
                            Console.WriteLine($"      ✓ Extracted Layout Summary from PBIX");
                        }
                        else
                        {
                            Console.WriteLine($"      ! PBIX export failed: {string.Join(", ", errors)}");
                        }
                        
                        analysis.Reports.Add(reportDef);
                    }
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