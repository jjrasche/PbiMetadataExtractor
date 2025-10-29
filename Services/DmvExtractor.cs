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

    private static List<Dictionary<string, object?>> DataTableToList(DataTable table)
    {
        var list = new List<Dictionary<string, object?>>();
        
        foreach (DataRow row in table.Rows)
        {
            var dict = new Dictionary<string, object?>();
            foreach (DataColumn col in table.Columns)
            {
                dict[col.ColumnName] = row[col] == DBNull.Value ? null : row[col];
            }
            list.Add(dict);
        }
        
        return list;
    }

    private static Dictionary<string, List<Dictionary<string, object?>>> EnrichData(
        Dictionary<string, List<Dictionary<string, object?>>> rawData)
    {
        // Build lookups
        var tableLookup = new Dictionary<ulong, string>();
        foreach (var table in rawData["tables"])
        {
            if (table["ID"] != null && table["Name"] != null)
                tableLookup[Convert.ToUInt64(table["ID"])] = table["Name"]!.ToString()!;
        }
        
        var columnLookup = new Dictionary<ulong, string>();
        foreach (var column in rawData["columns"])
        {
            if (column["ID"] != null && column["Name"] != null)
                columnLookup[Convert.ToUInt64(column["ID"])] = column["Name"]!.ToString()!;
        }

        // Enrich measures and remove IDs
        foreach (var measure in rawData["measures"])
        {
            if (measure["TableID"] != null)
            {
                var tableId = Convert.ToUInt64(measure["TableID"]);
                measure["TableName"] = tableLookup.GetValueOrDefault(tableId, "");
            }
            measure.Remove("TableID");
        }

        // Enrich columns and remove IDs
        foreach (var column in rawData["columns"])
        {
            if (column["TableID"] != null)
            {
                var tableId = Convert.ToUInt64(column["TableID"]);
                column["TableName"] = tableLookup.GetValueOrDefault(tableId, "");
            }
            column.Remove("ID");
            column.Remove("TableID");
        }

        // Enrich relationships, convert behavior to readable, remove IDs
        foreach (var rel in rawData["relationships"])
        {
            if (rel["FromTableID"] != null)
                rel["FromTable"] = tableLookup.GetValueOrDefault(Convert.ToUInt64(rel["FromTableID"]), "");
            
            if (rel["ToTableID"] != null)
                rel["ToTable"] = tableLookup.GetValueOrDefault(Convert.ToUInt64(rel["ToTableID"]), "");
            
            if (rel["FromColumnID"] != null)
                rel["FromColumn"] = columnLookup.GetValueOrDefault(Convert.ToUInt64(rel["FromColumnID"]), "");
            
            if (rel["ToColumnID"] != null)
                rel["ToColumn"] = columnLookup.GetValueOrDefault(Convert.ToUInt64(rel["ToColumnID"]), "");
            
            // Convert CrossFilteringBehavior to readable string
            if (rel["CrossFilteringBehavior"] != null)
            {
                var behavior = Convert.ToInt32(rel["CrossFilteringBehavior"]);
                rel["CrossFilteringBehavior"] = behavior switch
                {
                    1 => "SingleDirection",
                    2 => "BothDirections",
                    3 => "Automatic",
                    _ => "Unknown"
                };
            }
            
            // Remove IDs and GUID name
            rel.Remove("Name");
            rel.Remove("FromTableID");
            rel.Remove("ToTableID");
            rel.Remove("FromColumnID");
            rel.Remove("ToColumnID");
        }

        // Enrich hierarchies and remove IDs
        foreach (var hierarchy in rawData["hierarchies"])
        {
            if (hierarchy["TableID"] != null)
            {
                var tableId = Convert.ToUInt64(hierarchy["TableID"]);
                hierarchy["TableName"] = tableLookup.GetValueOrDefault(tableId, "");
            }
            hierarchy.Remove("ID");
            hierarchy.Remove("TableID");
        }

        // Simplify partitions - keep only TableName and Mode
        foreach (var partition in rawData["partitions"])
        {
            if (partition["TableID"] != null)
            {
                var tableId = Convert.ToUInt64(partition["TableID"]);
                partition["TableName"] = tableLookup.GetValueOrDefault(tableId, "");
            }
            
            // Remove unnecessary fields
            partition.Remove("Name");
            partition.Remove("TableID");
            partition.Remove("State");
            partition.Remove("RefreshedTime");
        }

        // Remove IDs from tables
        foreach (var table in rawData["tables"])
        {
            table.Remove("ID");
        }

        return rawData;
    }
}