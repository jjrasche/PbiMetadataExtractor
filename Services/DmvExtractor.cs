using Microsoft.AnalysisServices.AdomdClient;
using System.Data;

namespace PbiAnalyzer.Services;

public class DmvExtractor
{
    private static readonly Dictionary<string, string> DmvQueries = new()
    {
        ["measures"] = @"
            SELECT
                [Name],
                [Expression],
                [TableID],
                [FormatString]
            FROM $SYSTEM.TMSCHEMA_MEASURES",

        ["tables"] = @"
            SELECT
                [ID],
                [Name]
            FROM $SYSTEM.TMSCHEMA_TABLES",
            
        ["columns"] = @"
            SELECT
                [ID],
                [TableID],
                [ExplicitName]
            FROM $SYSTEM.TMSCHEMA_COLUMNS",
            
        ["relationships"] = @"
            SELECT 
                [Name],
                [FromTableID],
                [ToTableID],
                [FromColumnID],
                [ToColumnID],
                [CrossFilteringBehavior],
                [IsActive]
            FROM $SYSTEM.TMSCHEMA_RELATIONSHIPS",
            
        ["hierarchies"] = @"
            SELECT
                [ID],
                [Name],
                [TableID]
            FROM $SYSTEM.TMSCHEMA_HIERARCHIES",
            
        ["partitions"] = @"
            SELECT
                [Name],
                [TableID],
                [Mode],
                [QueryDefinition]
            FROM $SYSTEM.TMSCHEMA_PARTITIONS",
            
        ["roles"] = @"
            SELECT 
                [Name],
                [ModelPermission]
            FROM $SYSTEM.TMSCHEMA_ROLES"
    };

    public static Dictionary<string, List<Dictionary<string, object?>>> ExtractAll(
        string workspace, 
        string dataset, 
        string accessToken)
    {
        var results = new Dictionary<string, List<Dictionary<string, object?>>>();
        
        var connectionString = $"Provider=MSOLAP;" +
                              $"Data Source=powerbi://api.powerbi.com/v1.0/myorg/{workspace};" +
                              $"Initial Catalog={dataset};" +
                              $"User ID=;" +
                              $"Password={accessToken};" +
                              $"Persist Security Info=True;" +
                              $"Impersonation Level=Impersonate";

        using var connection = new AdomdConnection(connectionString);
        connection.Open();

        foreach (var (name, query) in DmvQueries)
        {
            Console.WriteLine($"    Extracting {name}...");
            try
            {
                using var command = new AdomdCommand(query, connection);
                using var adapter = new AdomdDataAdapter(command);
                var dataTable = new DataTable();
                adapter.Fill(dataTable);
                
                results[name] = DataTableToList(dataTable);
                Console.WriteLine($"      ✓ {dataTable.Rows.Count} rows");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"      ✗ Failed: {ex.Message}");
                results[name] = new List<Dictionary<string, object?>>();
            }
        }

        // Enrich with lookups
        return EnrichData(results);
    }

    private static List<Dictionary<string, object?>> DataTableToList(DataTable table) =>
        table.Rows.Cast<DataRow>()
            .Select(row => table.Columns.Cast<DataColumn>()
                .ToDictionary(col => col.ColumnName, col => row[col] == DBNull.Value ? null : row[col]))
            .ToList();

    private static Dictionary<string, List<Dictionary<string, object?>>> EnrichData(
        Dictionary<string, List<Dictionary<string, object?>>> rawData)
    {
        var tableLookup = rawData["tables"]
            .Where(t => t["ID"] != null && t["Name"] != null)
            .ToDictionary(t => Convert.ToUInt64(t["ID"]), t => t["Name"]!.ToString()!);

        var columnLookup = rawData["columns"]
            .Where(c => c["ID"] != null && c["ExplicitName"] != null)
            .ToDictionary(c => Convert.ToUInt64(c["ID"]), c => c["ExplicitName"]!.ToString()!);

        // Filter noise: auto-generated date tables and internal columns
        rawData["tables"] = FilterNoiseTables(rawData["tables"]);

        // Also filter columns that belong to noise tables (after table filtering)
        var validTableIds = new HashSet<ulong>(rawData["tables"]
            .Where(t => t["ID"] != null)
            .Select(t => Convert.ToUInt64(t["ID"])));

        rawData["columns"] = rawData["columns"]
            .Where(c => !IsNoiseColumn(c["ExplicitName"]?.ToString() ?? ""))
            .Where(c => c["TableID"] == null || validTableIds.Contains(Convert.ToUInt64(c["TableID"])))
            .ToList();

        rawData["partitions"] = FilterNoisePartitions(rawData["partitions"]);
        rawData["hierarchies"] = FilterNoiseHierarchies(rawData["hierarchies"]);

        rawData["measures"].ForEach(m => EnrichWithTableName(m, tableLookup));
        rawData["columns"].ForEach(c => { EnrichWithTableName(c, tableLookup); c.Remove("ID"); });
        rawData["relationships"].ForEach(r => EnrichRelationship(r, tableLookup, columnLookup));

        // Filter relationships that reference noise tables (after enrichment so we have table names)
        rawData["relationships"] = rawData["relationships"]
            .Where(r => !IsNoiseTable(r["FromTable"]?.ToString() ?? "") &&
                        !IsNoiseTable(r["ToTable"]?.ToString() ?? ""))
            .ToList();

        rawData["hierarchies"].ForEach(h => { EnrichWithTableName(h, tableLookup); h.Remove("ID"); });

        // Filter hierarchies that belong to noise tables (after enrichment so we have table names)
        rawData["hierarchies"] = rawData["hierarchies"]
            .Where(h => !IsNoiseTable(h["TableName"]?.ToString() ?? ""))
            .ToList();

        rawData["partitions"].ForEach(p => CleanPartitionName(p, tableLookup));

        // Filter partitions that belong to noise tables (after enrichment so we have table names)
        rawData["partitions"] = rawData["partitions"]
            .Where(p => !IsNoiseTable(p["TableName"]?.ToString() ?? ""))
            .ToList();
        rawData["tables"].ForEach(t => t.Remove("ID"));

        return rawData;
    }

    private static void EnrichWithTableName(Dictionary<string, object?> item, Dictionary<ulong, string> tableLookup)
    {
        if (item["TableID"] != null)
            item["TableName"] = tableLookup.GetValueOrDefault(Convert.ToUInt64(item["TableID"]), "");
        item.Remove("TableID");
    }

    private static void EnrichRelationship(
        Dictionary<string, object?> rel,
        Dictionary<ulong, string> tableLookup,
        Dictionary<ulong, string> columnLookup)
    {
        if (rel["FromTableID"] != null)
            rel["FromTable"] = tableLookup.GetValueOrDefault(Convert.ToUInt64(rel["FromTableID"]), "");
        if (rel["ToTableID"] != null)
            rel["ToTable"] = tableLookup.GetValueOrDefault(Convert.ToUInt64(rel["ToTableID"]), "");
        if (rel["FromColumnID"] != null)
            rel["FromColumn"] = columnLookup.GetValueOrDefault(Convert.ToUInt64(rel["FromColumnID"]), "");
        if (rel["ToColumnID"] != null)
            rel["ToColumn"] = columnLookup.GetValueOrDefault(Convert.ToUInt64(rel["ToColumnID"]), "");

        if (rel["CrossFilteringBehavior"] != null)
            rel["CrossFilteringBehavior"] = Convert.ToInt32(rel["CrossFilteringBehavior"]) switch
            {
                1 => "SingleDirection",
                2 => "BothDirections",
                3 => "Automatic",
                _ => "Unknown"
            };

        new[] { "Name", "FromTableID", "ToTableID", "FromColumnID", "ToColumnID" }
            .ToList().ForEach(k => rel.Remove(k));
    }

    private static bool IsNoiseTable(string tableName) =>
        tableName.StartsWith("LocalDateTable_") ||
        tableName.StartsWith("DateTableTemplate_");

    private static bool IsNoiseColumn(string columnName)
    {
        if (!columnName.Contains("-")) return false;

        var parts = columnName.Split('-');
        if (parts.Length < 5) return false;

        // Try to reconstruct GUID from last 5 parts (format: xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx)
        var possibleGuid = string.Join("-", parts.Skip(parts.Length - 5));
        return System.Guid.TryParse(possibleGuid, out _);
    }

    private static List<Dictionary<string, object?>> FilterNoiseTables(List<Dictionary<string, object?>> tables) =>
        tables.Where(t => t["Name"] != null && !IsNoiseTable(t["Name"]!.ToString()!)).ToList();

    private static List<Dictionary<string, object?>> FilterNoiseColumns(List<Dictionary<string, object?>> columns) =>
        columns.Where(c => c["ExplicitName"] != null && !IsNoiseColumn(c["ExplicitName"]!.ToString()!)).ToList();

    private static List<Dictionary<string, object?>> FilterNoisePartitions(List<Dictionary<string, object?>> partitions) =>
        partitions.Where(p => p["TableID"] != null).ToList();

    private static List<Dictionary<string, object?>> FilterNoiseHierarchies(List<Dictionary<string, object?>> hierarchies) =>
        hierarchies.Where(h => h["TableID"] != null).ToList();

    private static void CleanPartitionName(Dictionary<string, object?> partition, Dictionary<ulong, string> tableLookup)
    {
        if (partition["TableID"] != null)
        {
            var tableName = tableLookup.GetValueOrDefault(Convert.ToUInt64(partition["TableID"]), "");
            partition["TableName"] = tableName;

            // Remove GUID suffix from partition name, keep only readable part
            if (partition["Name"] != null)
            {
                var name = partition["Name"]!.ToString()!;
                var guidIndex = name.LastIndexOf('-');
                if (guidIndex > 0 && System.Guid.TryParse(name.Substring(guidIndex + 1), out _))
                    partition["Name"] = name.Substring(0, guidIndex);
            }
        }
        partition.Remove("TableID");
    }

    public static Models.DataSourceSummary BuildDataSourceSummary(
        List<Dictionary<string, object?>> partitions)
    {
        var summary = new Models.DataSourceSummary();
        var sources = new Dictionary<string, Models.DataSourceInfo>();
        var sourceTables = new List<Models.SourceTableInfo>();

        foreach (var partition in partitions)
        {
            var tableName = partition["TableName"]?.ToString() ?? "";

            // Skip noise tables (auto-generated date tables)
            if (IsNoiseTable(tableName))
                continue;

            var queryDef = partition["QueryDefinition"]?.ToString() ?? "";
            var mode = partition["Mode"] != null ? Convert.ToInt32(partition["Mode"]) : 0;

            var tableInfo = new Models.SourceTableInfo
            {
                PowerBiTable = tableName,
                IsCalculated = mode == 1,
                SourceType = DetermineSourceType(queryDef),
                ExternalTables = ExtractExternalTables(queryDef)
            };

            sourceTables.Add(tableInfo);

            // Extract data source info
            if (!string.IsNullOrEmpty(queryDef) && queryDef.Contains("Sql.Database"))
            {
                var (server, database) = ExtractSqlConnection(queryDef);
                var key = $"SQL:{server}:{database}";

                if (!sources.ContainsKey(key))
                {
                    sources[key] = new Models.DataSourceInfo
                    {
                        Type = "SQL Server",
                        Server = server,
                        Database = database,
                        TablesUsing = new List<string>()
                    };
                }
                sources[key].TablesUsing.Add(tableName);
            }
            else if (!string.IsNullOrEmpty(queryDef) && queryDef.Contains("Excel.Workbook"))
            {
                var filePath = ExtractExcelPath(queryDef);
                var key = $"Excel:{filePath}";

                if (!sources.ContainsKey(key))
                {
                    sources[key] = new Models.DataSourceInfo
                    {
                        Type = "Excel",
                        FilePath = filePath,
                        TablesUsing = new List<string>()
                    };
                }
                sources[key].TablesUsing.Add(tableName);
            }
        }

        summary.Sources = sources.Values.ToList();
        summary.TotalSources = summary.Sources.Count;
        summary.SourceTables = sourceTables;

        return summary;
    }

    private static string DetermineSourceType(string queryDef)
    {
        if (string.IsNullOrEmpty(queryDef)) return "Calculated";
        if (queryDef.Contains("Sql.Database")) return "SQL Server";
        if (queryDef.Contains("Excel.Workbook")) return "Excel";
        if (queryDef.Contains("Web.Contents")) return "Web API";
        if (queryDef.Contains("Calendar(")) return "Generated";
        return "Other";
    }

    private static (string server, string database) ExtractSqlConnection(string queryDef)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            queryDef, @"Sql\.Database\(\s*\\?""([^""]+)\\?""\s*,\s*\\?""([^""]+)");
        return match.Success ? (match.Groups[1].Value, match.Groups[2].Value) : ("", "");
    }

    private static string ExtractExcelPath(string queryDef)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            queryDef, @"File\.Contents\(\s*\\?""([^""]+)");
        return match.Success ? match.Groups[1].Value : "";
    }

    private static List<string> ExtractExternalTables(string queryDef)
    {
        var tables = new HashSet<string>();
        var matches = System.Text.RegularExpressions.Regex.Matches(
            queryDef, @"(?:FROM|JOIN)\s+(?:\[?dbo\]?\.)?\[?(\w+)\]?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        foreach (System.Text.RegularExpressions.Match match in matches)
        {
            var table = match.Groups[1].Value;
            if (table != "dbo") tables.Add(table);
        }

        return tables.ToList();
    }
}