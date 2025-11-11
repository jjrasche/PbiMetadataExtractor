# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

**PbiAnalyzer** is a Power BI workspace metadata extraction tool designed for LLM-based pattern analysis and standards compliance checking. It extracts comprehensive data model information, report layouts, and metadata from Power BI workspaces into LLM-friendly JSON format.

## Build & Run Commands

```bash
# Build the project
dotnet build

# Run the analyzer
dotnet run

# Clean build artifacts
dotnet clean
```

## Architecture

### Three-Layer Extraction Pipeline

1. **DMV Extraction (via XMLA)** - `Services/DmvExtractor.cs`
   - Connects to Power BI XMLA endpoint using ADOMD.NET
   - Queries Tabular Model schema DMVs (`$SYSTEM.TMSCHEMA_*`)
   - Extracts: measures with DAX expressions, tables, columns, relationships (with cardinality/filter direction), hierarchies, partitions, roles
   - Enriches data by resolving ID lookups to human-readable names (tables, columns)
   - Simplifies relationship filter behavior codes to readable strings (SingleDirection, BothDirections, Automatic)

2. **PBIX Layout Extraction** - `Services/PbixExtractor.cs`
   - Downloads PBIX files via Power BI REST API Export endpoint
   - Unzips PBIX (standard ZIP format) to extract `Report/Layout` file
   - Parses Layout JSON (UTF-16 LE or UTF-8 encoding) to extract visual summaries
   - Extracts per visual: type, measures/dimensions used, configuration (data labels, legend, totals, conditional formatting), theme vs custom colors, action button configs
   - Extracts per page: name, size, background color, page-level filters, visual distribution

3. **REST API Metadata** - `Services/PowerBiRestClient.cs`
   - Authenticates using MSAL (Microsoft.Identity.Client) with interactive browser flow
   - Discovers workspaces by name, enumerates datasets and reports
   - Retrieves report page definitions and refresh history
   - Handles PBIX export for layout extraction

### Data Flow

```
Program.cs (Main)
  ├─> Authenticate (MSAL)
  ├─> Get Workspace ID by name
  ├─> Get all Datasets in workspace
  └─> For each Dataset:
       ├─> DmvExtractor.ExtractAll() → DMV data
       ├─> Get Reports for this Dataset
       └─> For each Report:
            ├─> PowerBiRestClient.GetReportDefinitionAsync() → Page metadata
            └─> PbixExtractor.ExtractLayoutSummaryAsync() → Visual layout summary
```

### Output Format

Each dataset generates a timestamped JSON file: `output/{DatasetName}_{timestamp}.json`

Structure (defined in `Models/DatasetAnalysis.cs`):
- `metadata`: dataset/workspace identifiers, extraction timestamp, success flag
- `dmv_data`: measures, tables, columns, relationships, hierarchies, partitions, roles (all enriched with human-readable names)
- `reports[]`: array of report definitions, each containing:
  - `pages`: basic page metadata from REST API
  - `layout_summary`: parsed PBIX layout (pages, visuals, distributions)
  - `pbix_export_success`: whether PBIX extraction succeeded
  - `export_errors[]`: any errors encountered

## Configuration

Edit constants in `Program.cs`:

```csharp
private const string WORKSPACE_NAME = "PC Team";  // Target workspace name (case-sensitive)
private const string TENANT_ID = "...";           // Your Azure AD tenant ID
private const string CLIENT_ID = "...";           // Power BI default client ID for interactive auth
```

## Authentication

Uses MSAL with interactive browser authentication:
- **Scope**: `https://analysis.windows.net/powerbi/api/.default` (covers both XMLA and REST API)
- **Flow**: Attempts silent auth first, falls back to interactive login
- **Client**: Uses Power BI's default public client ID for delegated permissions

## Key Dependencies

- **Microsoft.AnalysisServices.AdomdClient** (v19.106.1): XMLA/DMV queries against Analysis Services
- **Microsoft.Identity.Client** (v4.66.2): Azure AD authentication (MSAL)
- **System.Text.Json** (v8.0.5): JSON serialization with camelCase property names

## Common Issues & Error Handling

**DMV Extraction Failures**:
- Dataset must support XMLA (Premium workspace required)
- User needs appropriate permissions
- Tool continues processing, logs errors in `metadata.errors[]`

**PBIX Export Failures**:
- Live connection reports cannot be exported
- Insufficient export permissions
- Report uses legacy format (pre-PBIX)
- Errors logged in `report.export_errors[]`, tool continues with other reports

**Layout Parsing**:
- Tries UTF-16 LE encoding first (most common), falls back to UTF-8
- Handles missing Layout files gracefully (older report formats)
- Partial failures during visual parsing are logged but don't halt extraction

**Temp File Cleanup**:
- PBIX files extracted to `temp_pbix/` directory
- Individual extraction folders deleted immediately after processing
- Final cleanup via `PbixExtractor.CleanupTempDirectory()` before exit

## Code Patterns

**Error Handling Philosophy**: Fail gracefully at the item level, continue processing siblings
- If one dataset fails: log error, continue to next dataset
- If PBIX export fails: log error, continue with DMV data and next report
- If visual parsing fails: skip that visual, continue with other visuals

**ID Enrichment Pattern** (DmvExtractor):
- Build lookup dictionaries for tables and columns (ID → Name)
- Enrich child entities by resolving foreign key IDs to readable names
- Remove raw IDs from final output for cleaner LLM consumption

**Encoding Handling** (PbixExtractor):
- PBIX Layout files typically use UTF-16 LE with BOM
- Strip null/BOM characters before JSON parsing
- UTF-8 fallback for edge cases
