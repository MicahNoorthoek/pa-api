# ERP Transaction Portal

ASP.NET Core MVC portal for querying a local PostgreSQL `erpextracts` schema.

## What this project does

- Searches **incoming ERP transactions** from `erpextracts.mseg_archive`
- Searches **outbound FTZ/export feed transactions** from:
  - `receipt_feed_archive`
  - `shipment_feed_archive`
  - `adjustment_feed_archive`
  - `scrap_feed_archive`
  - `production_issue_feed_archive`
  - `production_completion_feed_archive`
  - `part_number_change_feed_archive`
- Shows **balance discrepancies** from `erpextracts.discrepancy_view`
- Shows **tracked plants/locations** from `erpextracts.storage_locations`
- Shows **integration health** from `erpextracts.debug_log`, `erpextracts.feed_errors`, and raw staging tables

This mapping is based on the uploaded schema and procedures, including `interpret_mseg`, `interpret_loaded_files`, `load_files`, `sapmapping2ftz`, `storage_locations`, `zone_locations`, and the archive feed tables. See the uploaded schema reference.

## Features

- Category switcher
- Full text search by category
- Filters for part number, plant, and date range
- Dashboard cards for counts
- Integration-health side panel
- Top discrepancy side panel
- Tracked location side panel

## Prerequisites

- .NET 8 SDK
- PostgreSQL access from the Windows server
- `nuget.org` enabled for package restore

## Configuration

Edit `appsettings.json`:

```json
{
  "ConnectionStrings": {
    "Postgres": "Host=localhost;Port=5432;Database=postgres;Username=postgres;Password=change-me"
  }
}
```

## Run locally

```powershell
dotnet restore
dotnet run
```

Then browse to the local URL shown by ASP.NET.

## Publish for Windows Server

```powershell
dotnet publish -c Release -o .\publish
```

Host the published output behind IIS or run it directly with Kestrel.

## Notes

- Date fields in the ERP schema are often stored as `varchar`, so the project includes defensive date parsing in SQL for `YYYY-MM-DD`, `YYYYMMDD`, and `MM/DD/YYYY` formats.
- Search is implemented with parameterized SQL using `Npgsql`.
- The project assumes the schema objects referenced in the uploaded SQL already exist in PostgreSQL.
# pa-project-api
