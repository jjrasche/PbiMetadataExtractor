# Power BI Workspace Analyzer

Comprehensive analysis tool designed for **LLM-based pattern analysis** and **standards compliance checking**.

## Purpose

This tool extracts complete Power BI workspace metadata into LLM-friendly JSON format to:

1. **Initial Analysis:** Understand organizational patterns across all reports and datasets
2. **Standards Definition:** Identify best practices and establish Power BI standards
3. **Compliance Checking:** Validate new reports against organizational guidelines
4. **Pattern Recognition:** Detect naming conventions, DAX patterns, and visual layouts

## What It Extracts

**Per Dataset:**
- **Data Model** (via XMLA/DMV queries)
  - Measures with full DAX expressions
  - Tables, columns, data types
  - Relationships with cardinality and filter direction
  - Hierarchies, partitions, and roles

- **Report Layouts** (via PBIX export)
  - Visual positions and types
  - Chart configurations
  - Filter and slicer settings
  - Page organization

- **Metadata** (via REST API)
  - Page definitions
  - Refresh history
  - Dataset/report properties

## Quick Start

### Prerequisites
- .NET 8.0 SDK
- Power BI Premium workspace access (for XMLA)
- Export permissions for PBIX files

### Build & Run

```bash
dotnet build
dotnet run
```

## Configuration

Edit `Program.cs` constants:

```csharp
private const string WORKSPACE_NAME = "PC Team";
private const string TENANT_ID = "YOUR_TENANT_ID";
```

## Output

Creates `output/` directory with files named:
```
{DatasetName}_{timestamp}.json
```

Example: `PC_Executive_Dashboard_20251027_150322.json`

## JSON Structure

```json
{
  "metadata": {
    "dataset_name": "...",
    "workspace_name": "...",
    "extracted_at": "...",
    "extraction_success": true
  },
  "dmv_data": {
    "measures": [...],      // DAX expressions, format strings
    "tables": [...],
    "columns": [...],
    "relationships": [...],  // cardinality, filter direction
    "hierarchies": [...],
    "partitions": [...],
    "roles": [...]
  },
  "reports": [
    {
      "report_name": "...",
      "pages": {...},              // Basic page metadata
      "layout": {...},             // Full visual layout from PBIX
      "pbix_export_success": true,
      "export_errors": []
    }
  ],
  "refresh_history": {...}
}
```

## Authentication

Uses interactive browser auth with default Power BI client ID.
Requires scopes:
- `https://analysis.windows.net/powerbi/api/.default` (XMLA + REST)

## LLM Analysis Workflow

1. **Extract:** Run this tool to generate comprehensive JSON files
2. **Analyze:** Feed JSON to LLM for pattern identification
3. **Document:** LLM helps establish organizational standards
4. **Validate:** Run on new reports to check compliance

Example prompts for LLM analysis:
- "Analyze naming conventions across all measures"
- "Identify common DAX patterns and suggest standards"
- "What visual layout approaches are most common?"
- "Does this new report follow our organizational patterns?"

## Troubleshooting

**"Workspace not found":** Check exact workspace name (case-sensitive)

**DMV extraction fails:** Dataset might not support XMLA or you lack permissions

**PBIX export fails:** 
- Report may use live connection (no PBIX available)
- Insufficient export permissions
- Report is too old (pre-PBIX format)
- Tool will continue processing and log errors

**No report pages:** Some reports don't expose page definitions via API

**ADOMD verbose logging:** Suppressed automatically in code