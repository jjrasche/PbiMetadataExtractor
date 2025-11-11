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

    public async Task<string> GetWorkspaceNameByIdAsync(string workspaceId)
    {
        var url = $"{BASE_URL}/groups/{workspaceId}";
        var response = await _httpClient.GetAsync(url);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync();
        var result = JsonSerializer.Deserialize<JsonElement>(json);

        return result.GetProperty("name").GetString() ?? workspaceId;
    }

    public async Task<List<PowerBiDataset>> GetDatasetsInWorkspaceAsync(string workspaceId) =>
        (await FetchJsonArrayAsync($"{BASE_URL}/groups/{workspaceId}/datasets"))
            .Select(ds => new PowerBiDataset
            {
                Id = ds.GetProperty("id").GetString()!,
                Name = ds.GetProperty("name").GetString()!,
                ConfiguredBy = ds.TryGetProperty("configuredBy", out var cb) ? cb.GetString() : null,
                TargetStorageMode = ds.TryGetProperty("targetStorageMode", out var tsm) ? tsm.GetString() : null
            }).ToList();

    public async Task<List<PowerBiReport>> GetReportsInWorkspaceAsync(string workspaceId) =>
        (await FetchJsonArrayAsync($"{BASE_URL}/groups/{workspaceId}/reports"))
            .Select(r => new PowerBiReport
            {
                Id = r.GetProperty("id").GetString()!,
                Name = r.GetProperty("name").GetString()!,
                DatasetId = r.TryGetProperty("datasetId", out var did) ? did.GetString() : null,
                ReportType = r.TryGetProperty("reportType", out var rt) ? rt.GetString() : null,
                WebUrl = r.TryGetProperty("webUrl", out var wu) ? wu.GetString() : null
            }).ToList();

    public async Task<object?> GetReportDefinitionAsync(string workspaceId, string reportId) =>
        await TryFetchAsync($"{BASE_URL}/groups/{workspaceId}/reports/{reportId}/pages");

    public async Task<object?> GetRefreshHistoryAsync(string workspaceId, string datasetId) =>
        await TryFetchAsync($"{BASE_URL}/groups/{workspaceId}/datasets/{datasetId}/refreshes?$top=10");

    public async Task<byte[]?> ExportReportAsPbixAsync(string workspaceId, string reportId) =>
        await TryFetchBytesAsync($"{BASE_URL}/groups/{workspaceId}/reports/{reportId}/Export");

    private async Task<IEnumerable<JsonElement>> FetchJsonArrayAsync(string url)
    {
        var response = await _httpClient.GetAsync(url);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<JsonElement>(json).GetProperty("value").EnumerateArray();
    }

    private async Task<object?> TryFetchAsync(string url)
    {
        try
        {
            var response = await _httpClient.GetAsync(url);
            return response.IsSuccessStatusCode
                ? JsonSerializer.Deserialize<object>(await response.Content.ReadAsStringAsync())
                : null;
        }
        catch { return null; }
    }

    private async Task<byte[]?> TryFetchBytesAsync(string url)
    {
        try
        {
            var response = await _httpClient.GetAsync(url);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync() : null;
        }
        catch { return null; }
    }
}