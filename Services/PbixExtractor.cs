using System.IO.Compression;
using System.Text.Json;
using PbiAnalyzer.Models;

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
    /// Downloads PBIX file and extracts layout summary
    /// </summary>
    public async Task<(LayoutSummary? Summary, bool Success, List<string> Errors)> ExtractLayoutSummaryAsync(
        string workspaceId, 
        string reportId, 
        string reportName)
    {
        var errors = new List<string>();
        LayoutSummary? summary = null;
        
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
                    try
                    {
                        // Try reading as UTF-16 LE (common in PBIX files)
                        var layoutJson = await File.ReadAllTextAsync(layoutPath, System.Text.Encoding.Unicode);
                        layoutJson = layoutJson.Trim('\0', '\uFEFF');
                        
                        if (!string.IsNullOrWhiteSpace(layoutJson))
                        {
                            summary = ParseLayoutSummary(layoutJson);
                            Console.WriteLine($"      ✓ Parsed layout summary ({summary.Pages.Count} pages, {summary.TotalVisuals} visuals)");
                        }
                        else
                        {
                            errors.Add("Layout file is empty or unreadable");
                        }
                    }
                    catch (JsonException)
                    {
                        // Try UTF-8 encoding as fallback
                        try
                        {
                            var layoutJson = await File.ReadAllTextAsync(layoutPath, System.Text.Encoding.UTF8);
                            layoutJson = layoutJson.Trim('\0', '\uFEFF');
                            summary = ParseLayoutSummary(layoutJson);
                            Console.WriteLine($"      ✓ Parsed layout summary ({summary.Pages.Count} pages, {summary.TotalVisuals} visuals)");
                        }
                        catch (Exception ex)
                        {
                            errors.Add($"Layout file format error: {ex.Message}");
                        }
                    }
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

            return (summary, summary != null, errors);
        }
        catch (Exception ex)
        {
            errors.Add($"PBIX extraction failed: {ex.Message}");
            return (null, false, errors);
        }
    }

    private LayoutSummary ParseLayoutSummary(string layoutJson)
    {
        var summary = new LayoutSummary();
        var visualTypeCount = new Dictionary<string, int>();
        
        try
        {
            using var doc = JsonDocument.Parse(layoutJson);
            var root = doc.RootElement;
            
            // Get sections (pages)
            if (root.TryGetProperty("sections", out var sections))
            {
                foreach (var section in sections.EnumerateArray())
                {
                    var pageSummary = ParsePageSummary(section, visualTypeCount);
                    summary.Pages.Add(pageSummary);
                }
            }
            
            summary.TotalPages = summary.Pages.Count;
            summary.TotalVisuals = summary.Pages.Sum(p => p.VisualCount);
            summary.VisualTypeDistribution = visualTypeCount;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"      ! Warning: Error parsing layout details: {ex.Message}");
        }
        
        return summary;
    }

    private PageSummary ParsePageSummary(JsonElement section, Dictionary<string, int> visualTypeCount)
    {
        var pageSummary = new PageSummary();
        
        // Page name
        if (section.TryGetProperty("displayName", out var displayName))
            pageSummary.Name = displayName.GetString() ?? "Untitled";
        
        // Page size
        if (section.TryGetProperty("width", out var width) && 
            section.TryGetProperty("height", out var height))
        {
            pageSummary.PageSize = $"{width.GetDouble():F0}x{height.GetDouble():F0}";
        }
        
        // Background color
        if (section.TryGetProperty("config", out var configStr))
        {
            try
            {
                var config = JsonDocument.Parse(configStr.GetString() ?? "{}");
                if (config.RootElement.TryGetProperty("objects", out var objects))
                {
                    if (objects.TryGetProperty("background", out var background))
                    {
                        foreach (var bgProp in background.EnumerateArray())
                        {
                            if (bgProp.TryGetProperty("properties", out var props) &&
                                props.TryGetProperty("color", out var colorObj) &&
                                colorObj.TryGetProperty("solid", out var solid) &&
                                solid.TryGetProperty("color", out var colorExpr))
                            {
                                pageSummary.BackgroundColor = ExtractColorValue(colorExpr);
                                break;
                            }
                        }
                    }
                }
            }
            catch { /* Ignore config parsing errors */ }
        }
        
        // Page filters
        if (section.TryGetProperty("filters", out var filtersStr))
        {
            pageSummary.PageFilters = ParseFilters(filtersStr.GetString() ?? "[]");
        }
        
        // Visual containers
        if (section.TryGetProperty("visualContainers", out var containers))
        {
            foreach (var container in containers.EnumerateArray())
            {
                var visualSummary = ParseVisualSummary(container);
                if (visualSummary != null)
                {
                    pageSummary.Visuals.Add(visualSummary);
                    
                    // Update type distribution
                    if (!visualTypeCount.ContainsKey(visualSummary.Type))
                        visualTypeCount[visualSummary.Type] = 0;
                    visualTypeCount[visualSummary.Type]++;
                }
            }
        }
        
        pageSummary.VisualCount = pageSummary.Visuals.Count;
        
        // Group visuals by type
        pageSummary.VisualTypes = pageSummary.Visuals
            .GroupBy(v => v.Type)
            .ToDictionary(g => g.Key, g => g.Count());
        
        return pageSummary;
    }

    private VisualSummary? ParseVisualSummary(JsonElement container)
    {
        try
        {
            if (!container.TryGetProperty("config", out var configStr))
                return null;
            
            var config = JsonDocument.Parse(configStr.GetString() ?? "{}");
            var root = config.RootElement;
            
            if (!root.TryGetProperty("singleVisual", out var singleVisual))
                return null;
            
            var visual = new VisualSummary();
            
            // Visual type
            if (singleVisual.TryGetProperty("visualType", out var visualType))
                visual.Type = visualType.GetString() ?? "unknown";
            
            // Extract fields/measures used
            if (singleVisual.TryGetProperty("prototypeQuery", out var prototypeQuery))
            {
                ExtractFieldsFromQuery(prototypeQuery, visual);
            }
            
            // Extract visual-specific configurations
            if (singleVisual.TryGetProperty("objects", out var objects))
            {
                ExtractVisualConfiguration(objects, visual);
            }
            
            // Extract action button details
            if (visual.Type == "actionButton" && singleVisual.TryGetProperty("vcObjects", out var vcObjects))
            {
                ExtractActionButtonConfig(vcObjects, visual);
            }
            
            return visual;
        }
        catch
        {
            return null;
        }
    }

    private void ExtractFieldsFromQuery(JsonElement query, VisualSummary visual)
    {
        try
        {
            // Extract from Select
            if (query.TryGetProperty("Select", out var select))
            {
                foreach (var item in select.EnumerateArray())
                {
                    var field = ExtractFieldName(item);
                    if (!string.IsNullOrEmpty(field))
                    {
                        if (IsMeasure(item))
                            visual.Measures.Add(field);
                        else
                            visual.Dimensions.Add(field);
                    }
                }
            }
        }
        catch { /* Ignore query parsing errors */ }
    }

    private string? ExtractFieldName(JsonElement selectItem)
    {
        try
        {
            // Try Measure path
            if (selectItem.TryGetProperty("Measure", out var measure) &&
                measure.TryGetProperty("Property", out var measureProp))
            {
                return measureProp.GetString();
            }
            
            // Try Column path
            if (selectItem.TryGetProperty("Column", out var column))
            {
                if (column.TryGetProperty("Expression", out var expr) &&
                    expr.TryGetProperty("SourceRef", out var sourceRef) &&
                    sourceRef.TryGetProperty("Entity", out var entity))
                {
                    var table = entity.GetString();
                    if (column.TryGetProperty("Property", out var colProp))
                    {
                        var colName = colProp.GetString();
                        return $"{table}[{colName}]";
                    }
                }
            }
        }
        catch { }
        
        return null;
    }

    private bool IsMeasure(JsonElement selectItem)
    {
        return selectItem.TryGetProperty("Measure", out _);
    }

    private void ExtractVisualConfiguration(JsonElement objects, VisualSummary visual)
    {
        try
        {
            // Data labels
            if (objects.TryGetProperty("labels", out var labels))
            {
                visual.HasDataLabels = GetBoolProperty(labels, "show");
            }
            
            // Legend
            if (objects.TryGetProperty("legend", out var legend))
            {
                visual.LegendPosition = GetStringProperty(legend, "position");
            }
            
            // Totals
            if (objects.TryGetProperty("total", out var total))
            {
                visual.HasTotals = GetBoolProperty(total, "show");
            }
            
            // Conditional formatting
            if (objects.TryGetProperty("conditionalFormatting", out _))
            {
                visual.HasConditionalFormatting = true;
            }
            
            // Custom colors (check if using theme vs custom)
            visual.UsesThemeColors = !HasCustomColors(objects);
            if (!visual.UsesThemeColors)
            {
                visual.CustomColors = ExtractCustomColors(objects);
            }
        }
        catch { }
    }

    private void ExtractActionButtonConfig(JsonElement vcObjects, VisualSummary visual)
    {
        try
        {
            if (vcObjects.TryGetProperty("visualLink", out var visualLink))
            {
                foreach (var link in visualLink.EnumerateArray())
                {
                    if (link.TryGetProperty("properties", out var props))
                    {
                        if (props.TryGetProperty("type", out var typeExpr))
                        {
                            visual.ActionType = ExtractLiteralValue(typeExpr);
                        }
                    }
                }
            }
        }
        catch { }
    }

    private bool GetBoolProperty(JsonElement obj, string propName)
    {
        try
        {
            foreach (var item in obj.EnumerateArray())
            {
                if (item.TryGetProperty("properties", out var props) &&
                    props.TryGetProperty(propName, out var showProp) &&
                    showProp.TryGetProperty("expr", out var expr))
                {
                    return ExtractLiteralValue(expr)?.ToLower() == "true";
                }
            }
        }
        catch { }
        return false;
    }

    private string? GetStringProperty(JsonElement obj, string propName)
    {
        try
        {
            foreach (var item in obj.EnumerateArray())
            {
                if (item.TryGetProperty("properties", out var props) &&
                    props.TryGetProperty(propName, out var valueProp) &&
                    valueProp.TryGetProperty("expr", out var expr))
                {
                    return ExtractLiteralValue(expr);
                }
            }
        }
        catch { }
        return null;
    }

    private bool HasCustomColors(JsonElement objects)
    {
        try
        {
            if (objects.TryGetProperty("dataColors", out var dataColors))
                return true;
            
            if (objects.TryGetProperty("fill", out var fill))
            {
                foreach (var item in fill.EnumerateArray())
                {
                    if (item.TryGetProperty("properties", out var props) &&
                        props.TryGetProperty("color", out var color) &&
                        color.TryGetProperty("solid", out var solid))
                    {
                        // If it has explicit color (not ThemeDataColor), it's custom
                        if (solid.TryGetProperty("color", out var colorExpr) &&
                            colorExpr.TryGetProperty("expr", out var expr) &&
                            expr.TryGetProperty("Literal", out _))
                        {
                            return true;
                        }
                    }
                }
            }
        }
        catch { }
        return false;
    }

    private List<string> ExtractCustomColors(JsonElement objects)
    {
        var colors = new List<string>();
        try
        {
            if (objects.TryGetProperty("dataColors", out var dataColors))
            {
                foreach (var item in dataColors.EnumerateArray())
                {
                    if (item.TryGetProperty("properties", out var props) &&
                        props.TryGetProperty("fillColor", out var fillColor))
                    {
                        var color = ExtractColorValue(fillColor);
                        if (!string.IsNullOrEmpty(color))
                            colors.Add(color);
                    }
                }
            }
        }
        catch { }
        return colors;
    }

    private string? ExtractColorValue(JsonElement colorExpr)
    {
        try
        {
            if (colorExpr.TryGetProperty("solid", out var solid) &&
                solid.TryGetProperty("color", out var color) &&
                color.TryGetProperty("expr", out var expr) &&
                expr.TryGetProperty("Literal", out var literal) &&
                literal.TryGetProperty("Value", out var value))
            {
                return value.GetString()?.Trim('\'');
            }
        }
        catch { }
        return null;
    }

    private string? ExtractLiteralValue(JsonElement expr)
    {
        try
        {
            if (expr.TryGetProperty("expr", out var innerExpr))
                expr = innerExpr;
            
            if (expr.TryGetProperty("Literal", out var literal) &&
                literal.TryGetProperty("Value", out var value))
            {
                return value.GetString()?.Trim('\'');
            }
        }
        catch { }
        return null;
    }

    private List<string> ParseFilters(string filtersJson)
    {
        var filters = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(filtersJson);
            foreach (var filter in doc.RootElement.EnumerateArray())
            {
                var filterStr = ParseSingleFilter(filter);
                if (!string.IsNullOrEmpty(filterStr))
                    filters.Add(filterStr);
            }
        }
        catch { }
        return filters;
    }

    private string? ParseSingleFilter(JsonElement filter)
    {
        try
        {
            // Get table and column
            if (!filter.TryGetProperty("expression", out var expression) ||
                !expression.TryGetProperty("Column", out var column))
                return null;
            
            string? table = null;
            string? columnName = null;
            
            if (column.TryGetProperty("Expression", out var expr) &&
                expr.TryGetProperty("SourceRef", out var sourceRef) &&
                sourceRef.TryGetProperty("Entity", out var entity))
            {
                table = entity.GetString();
            }
            
            if (column.TryGetProperty("Property", out var prop))
            {
                columnName = prop.GetString();
            }
            
            // Get value
            if (!filter.TryGetProperty("filter", out var filterDef) ||
                !filterDef.TryGetProperty("Where", out var where))
                return null;
            
            foreach (var condition in where.EnumerateArray())
            {
                if (condition.TryGetProperty("Condition", out var cond) &&
                    cond.TryGetProperty("In", out var inClause) &&
                    inClause.TryGetProperty("Values", out var values))
                {
                    foreach (var valueArray in values.EnumerateArray())
                    {
                        foreach (var val in valueArray.EnumerateArray())
                        {
                            if (val.TryGetProperty("Literal", out var literal) &&
                                literal.TryGetProperty("Value", out var literalValue))
                            {
                                var value = literalValue.GetString()?.Trim('L');
                                return $"{table}[{columnName}] = {value}";
                            }
                        }
                    }
                }
            }
        }
        catch { }
        return null;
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