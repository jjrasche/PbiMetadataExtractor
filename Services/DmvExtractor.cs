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
                [FormatString],
                [IsHidden]
            FROM $SYSTEM.TMSCHEMA_MEASURES",
            
        ["tables"] = @"
            SELECT 
                [ID],
                [Name],
                [IsHidden]
            FROM $SYSTEM.TMSCHEMA_TABLES",
            
        ["columns"] = @"
            SELECT 
                [ID],
                [TableID],
                [Name],
                [DataType],
                [IsHidden]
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
                [TableID],
                [IsHidden]
            FROM $SYSTEM.TMSCHEMA_HIERARCHIES",
            
        ["partitions"] = @"
            SELECT 
                [Name],
                [TableID],
                [Mode],
                [State],
                [RefreshedTime]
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
            .Where(c => c["ID"] != null && c["Name"] != null)
            .ToDictionary(c => Convert.ToUInt64(c["ID"]), c => c["Name"]!.ToString()!);

        rawData["measures"].ForEach(m => EnrichWithTableName(m, tableLookup));
        rawData["columns"].ForEach(c => { EnrichWithTableName(c, tableLookup); c.Remove("ID"); });
        rawData["relationships"].ForEach(r => EnrichRelationship(r, tableLookup, columnLookup));
        rawData["hierarchies"].ForEach(h => { EnrichWithTableName(h, tableLookup); h.Remove("ID"); });
        rawData["partitions"].ForEach(p => {
            EnrichWithTableName(p, tableLookup);
            new[] { "Name", "State", "RefreshedTime" }.ToList().ForEach(k => p.Remove(k));
        });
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
}