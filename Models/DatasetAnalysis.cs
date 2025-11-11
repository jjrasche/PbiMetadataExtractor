using System.Text.Json.Serialization;

namespace PbiAnalyzer.Models;

public class DatasetAnalysis
{
    [JsonPropertyName("metadata")]
    public AnalysisMetadata Metadata { get; set; } = new();

    [JsonPropertyName("data_sources")]
    public DataSourceSummary DataSources { get; set; } = new();

    [JsonPropertyName("dmv_data")]
    public DmvData DmvData { get; set; } = new();

    [JsonPropertyName("power_query")]
    public PowerQueryData? PowerQueryData { get; set; }

    [JsonPropertyName("reports")]
    public List<ReportDefinition> Reports { get; set; } = new();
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
    
    [JsonPropertyName("layout_summary")]
    public LayoutSummary? LayoutSummary { get; set; }
    
    [JsonPropertyName("pbix_export_attempted")]
    public bool PbixExportAttempted { get; set; }
    
    [JsonPropertyName("pbix_export_success")]
    public bool PbixExportSuccess { get; set; }
    
    [JsonPropertyName("export_errors")]
    public List<string> ExportErrors { get; set; } = new();
}

public class LayoutSummary
{
    [JsonPropertyName("total_pages")]
    public int TotalPages { get; set; }
    
    [JsonPropertyName("total_visuals")]
    public int TotalVisuals { get; set; }
    
    [JsonPropertyName("visual_type_distribution")]
    public Dictionary<string, int> VisualTypeDistribution { get; set; } = new();
    
    [JsonPropertyName("pages")]
    public List<PageSummary> Pages { get; set; } = new();
}

public class PageSummary
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";
    
    [JsonPropertyName("visual_count")]
    public int VisualCount { get; set; }
    
    [JsonPropertyName("visual_types")]
    public Dictionary<string, int> VisualTypes { get; set; } = new();
    
    [JsonPropertyName("page_filters")]
    public List<string> PageFilters { get; set; } = new();
    
    [JsonPropertyName("background_color")]
    public string? BackgroundColor { get; set; }
    
    [JsonPropertyName("page_size")]
    public string? PageSize { get; set; }
    
    [JsonPropertyName("visuals")]
    public List<VisualSummary> Visuals { get; set; } = new();
}

public class VisualSummary
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "";
    
    [JsonPropertyName("measures")]
    public List<string> Measures { get; set; } = new();
    
    [JsonPropertyName("dimensions")]
    public List<string> Dimensions { get; set; } = new();
    
    [JsonPropertyName("has_data_labels")]
    public bool? HasDataLabels { get; set; }
    
    [JsonPropertyName("legend_position")]
    public string? LegendPosition { get; set; }
    
    [JsonPropertyName("has_totals")]
    public bool? HasTotals { get; set; }
    
    [JsonPropertyName("has_conditional_formatting")]
    public bool HasConditionalFormatting { get; set; }
    
    [JsonPropertyName("uses_theme_colors")]
    public bool UsesThemeColors { get; set; } = true;
    
    [JsonPropertyName("custom_colors")]
    public List<string> CustomColors { get; set; } = new();
    
    [JsonPropertyName("action_type")]
    public string? ActionType { get; set; }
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

public class PowerQueryData
{
    [JsonPropertyName("extraction_method")]
    public string ExtractionMethod { get; set; } = "";

    [JsonPropertyName("extraction_success")]
    public bool ExtractionSuccess { get; set; }

    [JsonPropertyName("errors")]
    public List<string> Errors { get; set; } = new();

    [JsonPropertyName("queries")]
    public List<PowerQueryDefinition> Queries { get; set; } = new();

    [JsonPropertyName("parameters")]
    public List<PowerQueryParameter> Parameters { get; set; } = new();
}

public class PowerQueryDefinition
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("m_code")]
    public string MCode { get; set; } = "";

    [JsonPropertyName("steps")]
    public List<string> Steps { get; set; } = new();

    [JsonPropertyName("is_parameter")]
    public bool IsParameter { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }
}

public class PowerQueryParameter
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("type")]
    public string Type { get; set; } = "";

    [JsonPropertyName("current_value")]
    public string? CurrentValue { get; set; }

    [JsonPropertyName("m_code")]
    public string MCode { get; set; } = "";

    [JsonPropertyName("description")]
    public string? Description { get; set; }
}
public class DataSourceSummary
{
    [JsonPropertyName("total_sources")]
    public int TotalSources { get; set; }

    [JsonPropertyName("sources")]
    public List<DataSourceInfo> Sources { get; set; } = new();

    [JsonPropertyName("source_tables")]
    public List<SourceTableInfo> SourceTables { get; set; } = new();
}

public class DataSourceInfo
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "";

    [JsonPropertyName("server")]
    public string? Server { get; set; }

    [JsonPropertyName("database")]
    public string? Database { get; set; }

    [JsonPropertyName("file_path")]
    public string? FilePath { get; set; }

    [JsonPropertyName("tables_using")]
    public List<string> TablesUsing { get; set; } = new();
}

public class SourceTableInfo
{
    [JsonPropertyName("power_bi_table")]
    public string PowerBiTable { get; set; } = "";

    [JsonPropertyName("source_type")]
    public string SourceType { get; set; } = "";

    [JsonPropertyName("external_tables")]
    public List<string> ExternalTables { get; set; } = new();

    [JsonPropertyName("is_calculated")]
    public bool IsCalculated { get; set; }
}
