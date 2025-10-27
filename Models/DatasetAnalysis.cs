using System.Text.Json.Serialization;

namespace PbiAnalyzer.Models;

public class DatasetAnalysis
{
    [JsonPropertyName("metadata")]
    public AnalysisMetadata Metadata { get; set; } = new();
    
    [JsonPropertyName("dmv_data")]
    public DmvData DmvData { get; set; } = new();
    
    [JsonPropertyName("reports")]
    public List<ReportDefinition> Reports { get; set; } = new();
    
    [JsonPropertyName("refresh_history")]
    public object? RefreshHistory { get; set; }
}

public class AnalysisMetadata
{
    [JsonPropertyName("dataset_name")]
    public string DatasetName { get; set; } = "";
    
    [JsonPropertyName("dataset_id")]
    public string DatasetId { get; set; } = "";
    
    [JsonPropertyName("workspace_name")]
    public string WorkspaceName { get; set; } = "";
    
    [JsonPropertyName("workspace_id")]
    public string WorkspaceId { get; set; } = "";
    
    [JsonPropertyName("extracted_at")]
    public DateTime ExtractedAt { get; set; }
    
    [JsonPropertyName("extraction_success")]
    public bool ExtractionSuccess { get; set; }
    
    [JsonPropertyName("errors")]
    public List<string> Errors { get; set; } = new();
}

public class DmvData
{
    [JsonPropertyName("measures")]
    public List<Dictionary<string, object?>> Measures { get; set; } = new();
    
    [JsonPropertyName("tables")]
    public List<Dictionary<string, object?>> Tables { get; set; } = new();
    
    [JsonPropertyName("columns")]
    public List<Dictionary<string, object?>> Columns { get; set; } = new();
    
    [JsonPropertyName("relationships")]
    public List<Dictionary<string, object?>> Relationships { get; set; } = new();
    
    [JsonPropertyName("hierarchies")]
    public List<Dictionary<string, object?>> Hierarchies { get; set; } = new();
    
    [JsonPropertyName("partitions")]
    public List<Dictionary<string, object?>> Partitions { get; set; } = new();
    
    [JsonPropertyName("roles")]
    public List<Dictionary<string, object?>> Roles { get; set; } = new();
}

public class ReportDefinition
{
    [JsonPropertyName("report_id")]
    public string ReportId { get; set; } = "";
    
    [JsonPropertyName("report_name")]
    public string ReportName { get; set; } = "";
    
    [JsonPropertyName("report_type")]
    public string? ReportType { get; set; }
    
    [JsonPropertyName("web_url")]
    public string? WebUrl { get; set; }
    
    [JsonPropertyName("pages")]
    public object? Pages { get; set; }
    
    [JsonPropertyName("raw_definition")]
    public object? RawDefinition { get; set; }
    
    [JsonPropertyName("layout")]
    public object? Layout { get; set; }
    
    [JsonPropertyName("pbix_export_attempted")]
    public bool PbixExportAttempted { get; set; }
    
    [JsonPropertyName("pbix_export_success")]
    public bool PbixExportSuccess { get; set; }
    
    [JsonPropertyName("export_errors")]
    public List<string> ExportErrors { get; set; } = new();
}

public class PowerBiDataset
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";
    
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";
    
    [JsonPropertyName("configuredBy")]
    public string? ConfiguredBy { get; set; }
    
    [JsonPropertyName("targetStorageMode")]
    public string? TargetStorageMode { get; set; }
}

public class PowerBiReport
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";
    
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";
    
    [JsonPropertyName("datasetId")]
    public string? DatasetId { get; set; }
    
    [JsonPropertyName("reportType")]
    public string? ReportType { get; set; }
    
    [JsonPropertyName("webUrl")]
    public string? WebUrl { get; set; }
}