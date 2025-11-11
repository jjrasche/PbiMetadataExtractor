using System.IO.Compression;
using System.Text;
using System.Text.Json;
using PbiAnalyzer.Models;

namespace PbiAnalyzer.Services;

public class PbixExtractor
{
    private readonly PowerBiRestClient _restClient;
    private const string TEMP_DIR = "temp_pbix";

    public PbixExtractor(PowerBiRestClient restClient) => _restClient = restClient;

    public async Task<(LayoutSummary? Summary, bool Success, List<string> Errors)> ExtractLayoutSummaryAsync(
        string workspaceId, string reportId, string reportName)
    {
        var errors = new List<string>();
        try
        {
            Console.WriteLine($"      Downloading PBIX...");
            var pbixBytes = await _restClient.ExportReportAsPbixAsync(workspaceId, reportId);
            if (pbixBytes == null)
            {
                errors.Add("Failed to export PBIX - may lack permissions or report uses live connection");
                return (null, false, errors);
            }

            Console.WriteLine($"      Downloaded {pbixBytes.Length / 1024}KB");
            var extractPath = Path.Combine(TEMP_DIR, Guid.NewGuid().ToString());
            Directory.CreateDirectory(extractPath);

            try
            {
                var pbixPath = Path.Combine(extractPath, $"{reportName}.pbix");
                await File.WriteAllBytesAsync(pbixPath, pbixBytes);
                Console.WriteLine($"      Extracting Layout JSON...");
                ZipFile.ExtractToDirectory(pbixPath, extractPath);

                var layoutPath = Path.Combine(extractPath, "Report", "Layout");
                if (!File.Exists(layoutPath))
                {
                    errors.Add("Layout file not found in PBIX - report may be in older format");
                    return (null, false, errors);
                }

                var (summary, parseErrors) = await ParseLayoutFileAsync(layoutPath);
                errors.AddRange(parseErrors);

                if (summary != null)
                    Console.WriteLine($"      ✓ Parsed layout summary ({summary.Pages.Count} pages, {summary.TotalVisuals} visuals)");

                return (summary, summary != null, errors);
            }
            finally
            {
                try { Directory.Delete(extractPath, true); } catch (IOException) { }
            }
        }
        catch (Exception ex)
        {
            errors.Add($"PBIX extraction failed: {ex.Message}");
            return (null, false, errors);
        }
    }

    private async Task<(LayoutSummary? Summary, List<string> Errors)> ParseLayoutFileAsync(string layoutPath)
    {
        var errors = new List<string>();
        foreach (var encoding in new[] { Encoding.Unicode, Encoding.UTF8 })
        {
            try
            {
                var layoutJson = (await File.ReadAllTextAsync(layoutPath, encoding)).Trim('\0', '\uFEFF');
                if (string.IsNullOrWhiteSpace(layoutJson))
                {
                    errors.Add("Layout file is empty or unreadable");
                    return (null, errors);
                }
                return (ParseLayoutSummary(layoutJson), errors);
            }
            catch (JsonException) when (encoding == Encoding.Unicode) { continue; }
            catch (Exception ex)
            {
                errors.Add($"Layout file format error: {ex.Message}");
                return (null, errors);
            }
        }
        return (null, errors);
    }

    private LayoutSummary ParseLayoutSummary(string layoutJson)
    {
        var summary = new LayoutSummary();
        var visualTypeCount = new Dictionary<string, int>();

        try
        {
            using var doc = JsonDocument.Parse(layoutJson);
            if (doc.RootElement.TryGetProperty("sections", out var sections))
            {
                summary.Pages.AddRange(sections.EnumerateArray()
                    .Select(s => ParsePageSummary(s, visualTypeCount)));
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
        var pageSummary = new PageSummary
        {
            Name = section.TryGetProperty("displayName", out var displayName)
                ? displayName.GetString() ?? "Untitled"
                : "Untitled",
            PageSize = section.TryGetProperty("width", out var width) &&
                       section.TryGetProperty("height", out var height)
                ? $"{width.GetDouble():F0}x{height.GetDouble():F0}"
                : null,
            BackgroundColor = ExtractBackgroundColor(section),
            PageFilters = section.TryGetProperty("filters", out var filtersStr)
                ? ParseFilters(filtersStr.GetString() ?? "[]")
                : new List<string>()
        };

        if (section.TryGetProperty("visualContainers", out var containers))
        {
            var visuals = containers.EnumerateArray()
                .Select(ParseVisualSummary)
                .Where(v => v != null)
                .Cast<VisualSummary>()
                .ToList();

            pageSummary.Visuals.AddRange(visuals);
            foreach (var visual in visuals)
                visualTypeCount[visual.Type] = visualTypeCount.GetValueOrDefault(visual.Type) + 1;
        }

        pageSummary.VisualCount = pageSummary.Visuals.Count;
        pageSummary.VisualTypes = pageSummary.Visuals
            .GroupBy(v => v.Type)
            .ToDictionary(g => g.Key, g => g.Count());

        return pageSummary;
    }

    private string? ExtractBackgroundColor(JsonElement section)
    {
        if (!section.TryGetProperty("config", out var configStr)) return null;

        try
        {
            var config = JsonDocument.Parse(configStr.GetString() ?? "{}");
            if (!config.RootElement.TryGetProperty("objects", out var objects) ||
                !objects.TryGetProperty("background", out var background)) return null;

            foreach (var bgProp in background.EnumerateArray())
            {
                if (bgProp.TryGetProperty("properties", out var props) &&
                    props.TryGetProperty("color", out var colorObj) &&
                    colorObj.TryGetProperty("solid", out var solid) &&
                    solid.TryGetProperty("color", out var colorExpr))
                {
                    return ExtractColorValue(colorExpr);
                }
            }
        }
        catch (JsonException) { }

        return null;
    }

    private VisualSummary? ParseVisualSummary(JsonElement container)
    {
        if (!container.TryGetProperty("config", out var configStr)) return null;

        try
        {
            var config = JsonDocument.Parse(configStr.GetString() ?? "{}");
            if (!config.RootElement.TryGetProperty("singleVisual", out var singleVisual)) return null;

            var visual = new VisualSummary
            {
                Type = singleVisual.TryGetProperty("visualType", out var visualType)
                    ? visualType.GetString() ?? "unknown"
                    : "unknown"
            };

            if (singleVisual.TryGetProperty("prototypeQuery", out var prototypeQuery))
                ExtractFieldsFromQuery(prototypeQuery, visual);

            if (singleVisual.TryGetProperty("objects", out var objects))
                ExtractVisualConfiguration(objects, visual);

            if (visual.Type == "actionButton" && singleVisual.TryGetProperty("vcObjects", out var vcObjects))
                ExtractActionButtonConfig(vcObjects, visual);

            return visual;
        }
        catch (JsonException) { return null; }
    }

    private void ExtractFieldsFromQuery(JsonElement query, VisualSummary visual)
    {
        if (!query.TryGetProperty("Select", out var select)) return;

        foreach (var item in select.EnumerateArray())
        {
            var field = ExtractFieldName(item);
            if (string.IsNullOrEmpty(field)) continue;

            if (IsMeasure(item))
                visual.Measures.Add(field);
            else
                visual.Dimensions.Add(field);
        }
    }

    private string? ExtractFieldName(JsonElement selectItem)
    {
        if (selectItem.TryGetProperty("Measure", out var measure) &&
            measure.TryGetProperty("Property", out var measureProp))
            return measureProp.GetString();

        if (selectItem.TryGetProperty("Column", out var column) &&
            column.TryGetProperty("Expression", out var expr) &&
            expr.TryGetProperty("SourceRef", out var sourceRef) &&
            sourceRef.TryGetProperty("Entity", out var entity) &&
            column.TryGetProperty("Property", out var colProp))
            return $"{entity.GetString()}[{colProp.GetString()}]";

        return null;
    }

    private bool IsMeasure(JsonElement selectItem) =>
        selectItem.TryGetProperty("Measure", out _);

    private void ExtractVisualConfiguration(JsonElement objects, VisualSummary visual)
    {
        if (objects.TryGetProperty("labels", out var labels))
            visual.HasDataLabels = GetPropertyValue<bool>(labels, "show", v => v?.ToLower() == "true");

        if (objects.TryGetProperty("legend", out var legend))
            visual.LegendPosition = GetPropertyValue<string>(legend, "position", v => v);

        if (objects.TryGetProperty("total", out var total))
            visual.HasTotals = GetPropertyValue<bool>(total, "show", v => v?.ToLower() == "true");

        if (objects.TryGetProperty("conditionalFormatting", out _))
            visual.HasConditionalFormatting = true;

        visual.UsesThemeColors = !HasCustomColors(objects);
        if (!visual.UsesThemeColors)
            visual.CustomColors = ExtractCustomColors(objects);
    }

    private void ExtractActionButtonConfig(JsonElement vcObjects, VisualSummary visual)
    {
        if (!vcObjects.TryGetProperty("visualLink", out var visualLink)) return;

        foreach (var link in visualLink.EnumerateArray())
        {
            if (link.TryGetProperty("properties", out var props) &&
                props.TryGetProperty("type", out var typeExpr))
            {
                visual.ActionType = ExtractLiteralValue(typeExpr);
                return;
            }
        }
    }

    private T? GetPropertyValue<T>(JsonElement obj, string propName, Func<string?, T?> converter)
    {
        foreach (var item in obj.EnumerateArray())
        {
            if (item.TryGetProperty("properties", out var props) &&
                props.TryGetProperty(propName, out var valueProp) &&
                valueProp.TryGetProperty("expr", out var expr))
            {
                return converter(ExtractLiteralValue(expr));
            }
        }
        return default;
    }

    private bool HasCustomColors(JsonElement objects)
    {
        if (objects.TryGetProperty("dataColors", out _)) return true;

        if (objects.TryGetProperty("fill", out var fill))
        {
            foreach (var item in fill.EnumerateArray())
            {
                if (item.TryGetProperty("properties", out var props) &&
                    props.TryGetProperty("color", out var color) &&
                    color.TryGetProperty("solid", out var solid) &&
                    solid.TryGetProperty("color", out var colorExpr) &&
                    colorExpr.TryGetProperty("expr", out var expr) &&
                    expr.TryGetProperty("Literal", out _))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private List<string> ExtractCustomColors(JsonElement objects)
    {
        if (!objects.TryGetProperty("dataColors", out var dataColors))
            return new List<string>();

        return dataColors.EnumerateArray()
            .Where(item => item.TryGetProperty("properties", out var props) &&
                          props.TryGetProperty("fillColor", out _))
            .Select(item => {
                item.TryGetProperty("properties", out var props);
                props.TryGetProperty("fillColor", out var fillColor);
                return ExtractColorValue(fillColor);
            })
            .Where(color => !string.IsNullOrEmpty(color))
            .ToList()!;
    }

    private string? ExtractColorValue(JsonElement colorExpr) =>
        colorExpr.TryGetProperty("solid", out var solid) &&
        solid.TryGetProperty("color", out var color) &&
        color.TryGetProperty("expr", out var expr) &&
        expr.TryGetProperty("Literal", out var literal) &&
        literal.TryGetProperty("Value", out var value)
            ? value.GetString()?.Trim('\'')
            : null;

    private string? ExtractLiteralValue(JsonElement expr)
    {
        if (expr.TryGetProperty("expr", out var innerExpr))
            expr = innerExpr;

        return expr.TryGetProperty("Literal", out var literal) &&
               literal.TryGetProperty("Value", out var value)
            ? value.GetString()?.Trim('\'')
            : null;
    }

    private List<string> ParseFilters(string filtersJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(filtersJson);
            return doc.RootElement.EnumerateArray()
                .Select(ParseSingleFilter)
                .Where(f => !string.IsNullOrEmpty(f))
                .ToList()!;
        }
        catch (JsonException) { return new List<string>(); }
    }

    private string? ParseSingleFilter(JsonElement filter)
    {
        if (!filter.TryGetProperty("expression", out var expression) ||
            !expression.TryGetProperty("Column", out var column)) return null;

        var table = column.TryGetProperty("Expression", out var expr) &&
                    expr.TryGetProperty("SourceRef", out var sourceRef) &&
                    sourceRef.TryGetProperty("Entity", out var entity)
            ? entity.GetString()
            : null;

        var columnName = column.TryGetProperty("Property", out var prop)
            ? prop.GetString()
            : null;

        if (!filter.TryGetProperty("filter", out var filterDef) ||
            !filterDef.TryGetProperty("Where", out var where)) return null;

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
                            return $"{table}[{columnName}] = {literalValue.GetString()?.Trim('L')}";
                        }
                    }
                }
            }
        }
        return null;
    }

    public async Task<PowerQueryData> ExtractPowerQueryAsync(string workspaceId, string reportId, string reportName)
    {
        var powerQueryData = new PowerQueryData { ExtractionMethod = "DataMashup" };
        var errors = new List<string>();

        try
        {
            Console.WriteLine($"      Extracting Power Query (M) code...");
            var pbixBytes = await _restClient.ExportReportAsPbixAsync(workspaceId, reportId);
            if (pbixBytes == null)
            {
                errors.Add("Failed to export PBIX for Power Query extraction");
                return new PowerQueryData { ExtractionSuccess = false, Errors = errors };
            }

            var extractPath = Path.Combine(TEMP_DIR, Guid.NewGuid().ToString());
            Directory.CreateDirectory(extractPath);

            try
            {
                var pbixPath = Path.Combine(extractPath, $"{reportName}.pbix");
                await File.WriteAllBytesAsync(pbixPath, pbixBytes);
                ZipFile.ExtractToDirectory(pbixPath, extractPath);

                var dataMashupPath = Path.Combine(extractPath, "DataMashup");
                if (!File.Exists(dataMashupPath))
                {
                    errors.Add("DataMashup file not found - report may use Enhanced Metadata format");
                    powerQueryData.ExtractionMethod = "Not Available";
                    powerQueryData.ExtractionSuccess = false;
                    powerQueryData.Errors = errors;
                    return powerQueryData;
                }

                var mCode = await ExtractDataMashupAsync(dataMashupPath);
                if (mCode == null)
                {
                    errors.Add("Failed to parse DataMashup file");
                    powerQueryData.ExtractionSuccess = false;
                    powerQueryData.Errors = errors;
                    return powerQueryData;
                }

                Console.WriteLine($"      ✓ Extracted Power Query M code ({mCode.Length} characters)");
                ParseMCodeIntoQueries(mCode, powerQueryData);
                Console.WriteLine($"      ✓ Parsed {powerQueryData.Queries.Count} queries and {powerQueryData.Parameters.Count} parameters");

                powerQueryData.ExtractionSuccess = true;
                powerQueryData.Errors = errors;
                return powerQueryData;
            }
            finally
            {
                try { Directory.Delete(extractPath, true); } catch (IOException) { }
            }
        }
        catch (Exception ex)
        {
            errors.Add($"Power Query extraction failed: {ex.Message}");
            powerQueryData.ExtractionSuccess = false;
            powerQueryData.Errors = errors;
            return powerQueryData;
        }
    }

    private async Task<string?> ExtractDataMashupAsync(string dataMashupPath)
    {
        try
        {
            var dataMashupBytes = await File.ReadAllBytesAsync(dataMashupPath);
            if (dataMashupBytes.Length < 8) return null;

            // Skip 8-byte header (DataMashup has offset before ZIP)
            var zipBytes = dataMashupBytes.Skip(8).ToArray();
            var mashupExtractPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            Directory.CreateDirectory(mashupExtractPath);

            try
            {
                var tempZipPath = Path.Combine(mashupExtractPath, "mashup.zip");
                await File.WriteAllBytesAsync(tempZipPath, zipBytes);
                ZipFile.ExtractToDirectory(tempZipPath, mashupExtractPath);

                var section1Path = Path.Combine(mashupExtractPath, "Formulas", "Section1.m");
                if (!File.Exists(section1Path)) return null;

                return (await File.ReadAllTextAsync(section1Path, Encoding.UTF8)).Trim('\uFEFF', '\0');
            }
            finally
            {
                try { Directory.Delete(mashupExtractPath, true); } catch (IOException) { }
            }
        }
        catch { return null; }
    }

    private void ParseMCodeIntoQueries(string mCode, PowerQueryData powerQueryData)
    {
        try
        {
            // Split by "shared" keyword to get individual query definitions
            var lines = mCode.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
            var currentQuery = new StringBuilder();
            string? currentQueryName = null;
            var inQuery = false;

            foreach (var line in lines)
            {
                var trimmed = line.Trim();

                // Skip section declaration
                if (trimmed.StartsWith("section ")) continue;

                // Detect start of new query
                if (trimmed.StartsWith("shared "))
                {
                    // Save previous query if exists
                    if (currentQueryName != null && currentQuery.Length > 0)
                    {
                        ProcessQuery(currentQueryName, currentQuery.ToString(), powerQueryData);
                        currentQuery.Clear();
                    }

                    // Extract query name (between "shared" and "=")
                    var nameMatch = System.Text.RegularExpressions.Regex.Match(trimmed, @"shared\s+(#?""[^""]+""|\w+)\s*=");
                    if (nameMatch.Success)
                    {
                        currentQueryName = nameMatch.Groups[1].Value.Trim('#', '"');
                        inQuery = true;

                        // Get the M code after the = sign
                        var equalsIndex = trimmed.IndexOf('=');
                        if (equalsIndex >= 0 && equalsIndex < trimmed.Length - 1)
                        {
                            currentQuery.AppendLine(trimmed.Substring(equalsIndex + 1).Trim());
                        }
                    }
                }
                else if (inQuery)
                {
                    currentQuery.AppendLine(line);

                    // Check if query ends (line ends with semicolon)
                    if (trimmed.EndsWith(";"))
                    {
                        if (currentQueryName != null)
                        {
                            ProcessQuery(currentQueryName, currentQuery.ToString().TrimEnd(';').Trim(), powerQueryData);
                            currentQuery.Clear();
                            currentQueryName = null;
                            inQuery = false;
                        }
                    }
                }
            }

            // Process last query if exists
            if (currentQueryName != null && currentQuery.Length > 0)
            {
                ProcessQuery(currentQueryName, currentQuery.ToString().TrimEnd(';').Trim(), powerQueryData);
            }
        }
        catch (Exception ex)
        {
            powerQueryData.Errors.Add($"M code parsing error: {ex.Message}");
        }
    }

    private void ProcessQuery(string name, string mCode, PowerQueryData powerQueryData)
    {
        var isParameter = mCode.Contains("IsParameterQuery=true", StringComparison.OrdinalIgnoreCase) ||
                         mCode.Contains("IsParameterQueryRequired=true", StringComparison.OrdinalIgnoreCase);

        if (isParameter)
        {
            var parameter = new PowerQueryParameter
            {
                Name = name,
                MCode = mCode,
                Type = ExtractParameterType(mCode),
                CurrentValue = ExtractParameterValue(mCode)
            };
            powerQueryData.Parameters.Add(parameter);
        }
        else
        {
            var query = new PowerQueryDefinition
            {
                Name = name,
                MCode = mCode,
                IsParameter = false,
                Steps = ExtractQuerySteps(mCode)
            };
            powerQueryData.Queries.Add(query);
        }
    }

    private string ExtractParameterType(string mCode)
    {
        var typeMatch = System.Text.RegularExpressions.Regex.Match(mCode, @"Type\s*=\s*""([^""]+)""");
        return typeMatch.Success ? typeMatch.Groups[1].Value : "Any";
    }

    private string? ExtractParameterValue(string mCode)
    {
        // Try to extract simple values before "meta"
        var metaIndex = mCode.IndexOf("meta ", StringComparison.OrdinalIgnoreCase);
        if (metaIndex > 0)
        {
            var valuePart = mCode.Substring(0, metaIndex).Trim();
            return valuePart.Length < 200 ? valuePart : valuePart.Substring(0, 200) + "...";
        }
        return null;
    }

    private List<string> ExtractQuerySteps(string mCode)
    {
        var steps = new List<string>();
        try
        {
            // Extract step names from let...in structure
            // Look for patterns like: StepName = ...
            var matches = System.Text.RegularExpressions.Regex.Matches(mCode,
                @"(?:let\s+|\s+)(#?""[^""]+""|\w+)\s*=");

            foreach (System.Text.RegularExpressions.Match match in matches)
            {
                var stepName = match.Groups[1].Value.Trim('#', '"');
                if (stepName != "let" && stepName != "in")
                    steps.Add(stepName);
            }
        }
        catch { }
        return steps;
    }

    public static void CleanupTempDirectory()
    {
        try { if (Directory.Exists(TEMP_DIR)) Directory.Delete(TEMP_DIR, true); }
        catch (IOException) { }
    }
}
