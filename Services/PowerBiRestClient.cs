using System.Net.Http.Headers;
using System.Text.Json;
using PbiAnalyzer.Models;

namespace PbiAnalyzer.Services;

public class PowerBiRestClient
{
    private readonly HttpClient _httpClient;
    private readonly string _accessToken;
    private const string BASE_URL = "https://api.powerbi.com/v1.0/myorg";

    public PowerBiRestClient(string accessToken)
    {
        _accessToken = accessToken;
        _httpClient = new HttpClient();
        _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        _httpClient.Timeout = TimeSpan.FromMinutes(5); // PBIX downloads can be large
    }

    public async Task<string> GetWorkspaceIdByNameAsync(string workspaceName)
    {
        var url = $"{BASE_URL}/groups?$filter=name eq '{workspaceName}'";
        var response = await _httpClient.GetAsync(url);
        response.EnsureSuccessStatusCode();
        
        var json = await response.Content.ReadAsStringAsync();
        var result = JsonSerializer.Deserialize<JsonElement>(json);
        
        var groups = result.GetProperty("value");
        if (groups.GetArrayLength() == 0)
            throw new Exception($"Workspace '{workspaceName}' not found");
        
        return groups[0].GetProperty("id").GetString()!;
    }

    public async Task<List<PowerBiDataset>> GetDatasetsInWorkspaceAsync(string workspaceId)
    {
        var url = $"{BASE_URL}/groups/{workspaceId}/datasets";
        var response = await _httpClient.GetAsync(url);
        response.EnsureSuccessStatusCode();
        
        var json = await response.Content.ReadAsStringAsync();
        var result = JsonSerializer.Deserialize<JsonElement>(json);
        
        var datasets = new List<PowerBiDataset>();
        foreach (var dataset in result.GetProperty("value").EnumerateArray())
        {
            datasets.Add(new PowerBiDataset
            {
                Id = dataset.GetProperty("id").GetString()!,
                Name = dataset.GetProperty("name").GetString()!,
                ConfiguredBy = dataset.TryGetProperty("configuredBy", out var cb) ? cb.GetString() : null,
                TargetStorageMode = dataset.TryGetProperty("targetStorageMode", out var tsm) ? tsm.GetString() : null
            });
        }
        
        return datasets;
    }

    public async Task<List<PowerBiReport>> GetReportsInWorkspaceAsync(string workspaceId)
    {
        var url = $"{BASE_URL}/groups/{workspaceId}/reports";
        var response = await _httpClient.GetAsync(url);
        response.EnsureSuccessStatusCode();
        
        var json = await response.Content.ReadAsStringAsync();
        var result = JsonSerializer.Deserialize<JsonElement>(json);
        
        var reports = new List<PowerBiReport>();
        foreach (var report in result.GetProperty("value").EnumerateArray())
        {
            reports.Add(new PowerBiReport
            {
                Id = report.GetProperty("id").GetString()!,
                Name = report.GetProperty("name").GetString()!,
                DatasetId = report.TryGetProperty("datasetId", out var did) ? did.GetString() : null,
                ReportType = report.TryGetProperty("reportType", out var rt) ? rt.GetString() : null,
                WebUrl = report.TryGetProperty("webUrl", out var wu) ? wu.GetString() : null
            });
        }
        
        return reports;
    }

    public async Task<object?> GetReportDefinitionAsync(string workspaceId, string reportId)
    {
        try
        {
            // Get report pages
            var pagesUrl = $"{BASE_URL}/groups/{workspaceId}/reports/{reportId}/pages";
            var pagesResponse = await _httpClient.GetAsync(pagesUrl);
            
            if (pagesResponse.IsSuccessStatusCode)
            {
                var pagesJson = await pagesResponse.Content.ReadAsStringAsync();
                return JsonSerializer.Deserialize<object>(pagesJson);
            }
            
            return null;
        }
        catch
        {
            return null;
        }
    }

    public async Task<object?> GetRefreshHistoryAsync(string workspaceId, string datasetId)
    {
        try
        {
            var url = $"{BASE_URL}/groups/{workspaceId}/datasets/{datasetId}/refreshes?$top=10";
            var response = await _httpClient.GetAsync(url);
            
            if (response.IsSuccessStatusCode)
            {
                var json = await response.Content.ReadAsStringAsync();
                return JsonSerializer.Deserialize<object>(json);
            }
            
            return null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Export report as PBIX file
    /// Returns null if export fails (permissions, live connection, etc.)
    /// </summary>
    public async Task<byte[]?> ExportReportAsPbixAsync(string workspaceId, string reportId)
    {
        try
        {
            var url = $"{BASE_URL}/groups/{workspaceId}/reports/{reportId}/Export";
            var response = await _httpClient.GetAsync(url);
            
            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadAsByteArrayAsync();
            }
            
            return null;
        }
        catch
        {
            return null;
        }
    }
}