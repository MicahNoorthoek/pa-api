using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using TransactionPortal.Models;

namespace TransactionPortal.Services;

public class PortalQueryService
{
    private readonly string _connectionString;

    public PortalQueryService(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("Postgres")
            ?? throw new InvalidOperationException("Missing Postgres connection string.");
    }

    public async Task<DashboardViewModel> BuildDashboardAsync(PortalFilter filter)
    {
        var model = new DashboardViewModel
        {
            SelectedCategory = string.IsNullOrWhiteSpace(filter.Category) ? "Incoming Transactions" : filter.Category,
            SearchText = filter.SearchText,
            StartDate = filter.StartDate,
            EndDate = filter.EndDate,
            Plant = filter.Plant,
            PartNumber = filter.PartNumber,
            Categories = new List<string>
            {
                "Incoming Transactions",
                "Outbound Transactions",
                "Balances",
                "Locations",
                "Integration Health"
            }
        };

        try
        {
            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.OpenAsync();

            model.QueryResults = await GetCategoryResultsAsync(conn, filter);
            model.TrackedLocations = await GetTrackedLocationsAsync(conn);
            model.Balances = await GetBalancesAsync(conn);
            model.Health = await GetHealthSummaryAsync(conn);
            model.Stats = await GetStatsAsync(conn);
            model.Plants = await GetPlantsAsync(conn);
        }
        catch (Exception ex)
        {
            model.ErrorMessage = ex.Message;
        }

        return model;
    }

    private async Task<List<Dictionary<string, object?>>> GetCategoryResultsAsync(NpgsqlConnection conn, PortalFilter filter)
    {
        var parameters = CreateCommonParameters(filter);
        string sql = filter.Category switch
        {
            "Incoming Transactions" => BuildIncomingSql(),
            "Outbound Transactions" => BuildOutboundSql(),
            "Balances" => BuildBalancesSql(),
            "Locations" => BuildLocationsSql(),
            "Integration Health" => BuildIntegrationHealthSql(),
            _ => BuildIncomingSql()
        };

        return await QueryToDictionaryListAsync(conn, sql, parameters.ToArray());
    }

    private static List<NpgsqlParameter> CreateCommonParameters(PortalFilter filter)
    {
        return new List<NpgsqlParameter>
        {
            CreateTextParameter("partNumber", filter.PartNumber),
            CreateTextParameter("plant", filter.Plant),
            CreateTextParameter("plantLike", string.IsNullOrWhiteSpace(filter.Plant) ? null : $"%{filter.Plant.Trim()}%"),
            CreateDateParameter("startDate", filter.StartDate),
            CreateDateParameter("endDate", filter.EndDate),
            CreateTextParameter("search", string.IsNullOrWhiteSpace(filter.SearchText) ? null : $"%{filter.SearchText.Trim()}%")
        };
    }

    private static NpgsqlParameter CreateTextParameter(string name, string? value)
    {
        var parameter = new NpgsqlParameter(name, NpgsqlDbType.Text);
        parameter.Value = string.IsNullOrWhiteSpace(value) ? DBNull.Value : value.Trim();
        return parameter;
    }

    private static NpgsqlParameter CreateDateParameter(string name, string? value)
    {
        var parameter = new NpgsqlParameter(name, NpgsqlDbType.Date);
        if (DateTime.TryParse(value, out var parsed))
        {
            parameter.Value = parsed.Date;
        }
        else
        {
            parameter.Value = DBNull.Value;
        }
        return parameter;
    }

    private static string SafeDateExpr(string field) => $@"
        case
            when trim({field}) ~ '^\d{{4}}-\d{{2}}-\d{{2}}$' then to_date(trim({field}), 'YYYY-MM-DD')
            when trim({field}) ~ '^\d{{8}}$' then to_date(trim({field}), 'YYYYMMDD')
            when trim({field}) ~ '^\d{{2}}/\d{{2}}/\d{{4}}$' then to_date(trim({field}), 'MM/DD/YYYY')
            when trim({field}) ~ '^\d{{4}}-\d{{2}}-\d{{2}} ' then to_date(substr(trim({field}), 1, 10), 'YYYY-MM-DD')
            when trim({field}) ~ '^\d{{2}}/\d{{2}}/\d{{4}} ' then to_date(substr(trim({field}), 1, 10), 'MM/DD/YYYY')
            else null
        end";

    private static string BuildIncomingSql()
    {
        var createDateExpr = SafeDateExpr("m.cpudt");
        return $@"
            select
                m.matnr as part_number,
                m.budat as posting_date,
                m.cpudt as create_date,
                m.time1 as create_time,
                m.mblnr as material_document,
                m.mjahr as material_year,
                m.zeile as line_item,
                m.bwart as movement_type,
                coalesce(map.ftzfeed, 'UNMAPPED') as mapped_feed_type,
                coalesce(map.description, '') as movement_description,
                m.werks as plant,
                m.lgort as storage_location,
                m.menge as quantity,
                m.meins as unit_of_measure,
                m.ebeln as po_number,
                m.ebelp as po_line,
                m.lifnr as vendor,
                m.charg as batch,
                m.xblnr as reference_document,
                m.sgtxt as item_text
            from erpextracts.mseg_archive m
            left join erpextracts.sapmapping2ftz map on m.bwart = map.bwart
            where (@partNumber is null or m.matnr = @partNumber)
              and (@plant is null or m.werks = @plant)
              and (@startDate is null or {createDateExpr} >= @startDate)
              and (@endDate is null or {createDateExpr} <= @endDate)
              and (
                    @search is null
                    or m.matnr ilike @search
                    or m.sgtxt ilike @search
                    or m.mblnr ilike @search
                    or m.ebeln ilike @search
                    or m.xblnr ilike @search
                    or coalesce(map.ftzfeed,'') ilike @search
                  )
            order by {createDateExpr} desc nulls last, m.mblnr desc, m.zeile desc
            limit 250;";
    }

    private static string BuildOutboundSql()
    {
        var dateExpr = SafeDateExpr("o.transaction_date");
        return $@"
            with outbound as (
                select
                    'RECEIPT' as feed_type,
                    part_number,
                    receipt_date as transaction_date,
                    quantity as quantity,
                    transaction_reference,
                    zone_status,
                    country_of_origin,
                    commercial_invoice_number as reference_1,
                    bill_of_lading_airwaybill as reference_2,
                    user_reference3 as location_reference,
                    user_reference4 as extra_reference
                from erpextracts.receipt_feed_archive
                union all
                select
                    'SHIPMENT', part_number, shipment_date, quantity_shipped, transaction_reference,
                    null, country_shipped_to, shipping_document, release_document_proxy, user_reference3, user_reference4
                from erpextracts.shipment_feed_archive
                union all
                select
                    'ADJUSTMENT', part_number, adjust_date, quantity_adjusted, transaction_reference,
                    null, null, user_reference1, user_reference2, user_reference3, user_reference4
                from erpextracts.adjustment_feed_archive
                union all
                select
                    'SCRAP', part_number, scrap_date, scrap_quantity, transaction_reference,
                    null, null, scrap_harmonized_tariff_schedule_number, user_reference1, user_reference3, user_reference4
                from erpextracts.scrap_feed_archive
                union all
                select
                    'PRODUCTION_ISSUE', part_number, issue_date, quantity_issued, transaction_reference,
                    null, null, production_order_number, quantity_per_completion_part_number, user_reference3, user_reference4
                from erpextracts.production_issue_feed_archive
                union all
                select
                    'PRODUCTION_COMPLETION', part_number, completion_date, quantity_completed, transaction_reference,
                    null, null, production_order_number, user_reference1, user_reference3, user_reference4
                from erpextracts.production_completion_feed_archive
                union all
                select
                    'PART_CHANGE', from_part_number, change_date, quantity_changed, transaction_reference,
                    null, null, to_part_number, change_linking_number, user_reference3, user_reference4
                from erpextracts.part_number_change_feed_archive
            )
            select *
            from outbound o
            where (@partNumber is null or o.part_number = @partNumber)
              and (@plantLike is null or coalesce(o.location_reference, '') ilike @plantLike)
              and (@startDate is null or {dateExpr} >= @startDate)
              and (@endDate is null or {dateExpr} <= @endDate)
              and (
                    @search is null
                    or o.feed_type ilike @search
                    or o.transaction_reference ilike @search
                    or coalesce(o.reference_1,'') ilike @search
                    or coalesce(o.reference_2,'') ilike @search
                    or coalesce(o.location_reference,'') ilike @search
                  )
            order by {dateExpr} desc nulls last
            limit 250;";
    }

    private static string BuildBalancesSql()
    {
        var dateExpr = SafeDateExpr("b.balance_date");
        return $@"
            select
                b.part_number,
                b.balance_date,
                b.balance_quantity
            from erpextracts.balance_feed_archive b
            where (@partNumber is null or b.part_number = @partNumber)
              and (@startDate is null or {dateExpr} >= @startDate)
              and (@endDate is null or {dateExpr} <= @endDate)
              and (@search is null or b.part_number ilike @search or b.balance_quantity ilike @search)
            order by {dateExpr} desc nulls last, b.part_number
            limit 250;";
    }

    private static string BuildLocationsSql()
    {
        return @"
            select
                plant,
                storage_location,
                location_type,
                description
            from erpextracts.storage_locations s
            where (@plant is null or s.plant = @plant)
              and (@search is null or s.storage_location ilike @search or s.description ilike @search or s.location_type ilike @search or s.plant ilike @search)
            order by plant, storage_location
            limit 250;";
    }

    private static string BuildIntegrationHealthSql()
    {
        return @"
            with recent_logs as (
                select calling_program, message, logtime,
                       row_number() over (order by logtime desc) as rn
                from erpextracts.debug_log
                where @search is null or calling_program ilike @search or message ilike @search
            ),
            error_counts as (
                select table_name, count(*) as error_count
                from erpextracts.feed_errors
                group by table_name
            )
            select
                l.calling_program,
                l.message,
                l.logtime,
                coalesce(ec.error_count, 0) as related_error_count
            from recent_logs l
            left join error_counts ec on ec.table_name = l.calling_program
            where l.rn <= 250
            order by l.logtime desc;";
    }

    private async Task<List<TrackedLocation>> GetTrackedLocationsAsync(NpgsqlConnection conn)
    {
        const string sql = @"
            select plant, storage_location, location_type, description
            from erpextracts.storage_locations
            order by plant, storage_location
            limit 25;";

        var items = new List<TrackedLocation>();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            items.Add(new TrackedLocation
            {
                Plant = reader["plant"]?.ToString() ?? string.Empty,
                StorageLocation = reader["storage_location"]?.ToString() ?? string.Empty,
                LocationType = reader["location_type"]?.ToString() ?? string.Empty,
                Description = reader["description"]?.ToString() ?? string.Empty
            });
        }
        return items;
    }

    private async Task<List<BalanceSummary>> GetBalancesAsync(NpgsqlConnection conn)
    {
        var dateExpr = SafeDateExpr("b.balance_date");
        var sql = $@"
            select b.part_number, b.balance_quantity, b.balance_date
            from erpextracts.balance_feed_archive b
            order by {dateExpr} desc nulls last, b.part_number
            limit 10;";

        var items = new List<BalanceSummary>();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            items.Add(new BalanceSummary
            {
                PartNumber = reader["part_number"]?.ToString() ?? string.Empty,
                BalanceQuantity = TryGetDecimal(reader["balance_quantity"]),
                BalanceDay = TryGetDateTime(reader["balance_date"])
            });
        }
        return items;
    }

    private async Task<HealthSummary> GetHealthSummaryAsync(NpgsqlConnection conn)
    {
        var cpudtExpr = SafeDateExpr("m.cpudt");
        var budatExpr = SafeDateExpr("m.budat");
        var sql = $@"
            with import_status as (
                select
                    max(case
                        when message ilike '%loaded%' then 'Success'
                        when message ilike '%fail%' then 'Failed'
                        when message ilike '%error%' then 'Failed'
                        else null
                    end) as daily_import_status,
                    max(logtime) as last_import_at
                from erpextracts.debug_log
                where calling_program = 'load_files' or message ilike '%loaded%'
            ),
            export_status as (
                select
                    max(case
                        when message ilike '%export%' then 'Success'
                        when message ilike '%fail%' then 'Failed'
                        when message ilike '%error%' then 'Failed'
                        else null
                    end) as daily_export_status,
                    max(logtime) filter (where message ilike '%export%') as last_export_at
                from erpextracts.debug_log
            ),
            latest_mseg as (
                select greatest(
                    coalesce(max({cpudtExpr}), date '1900-01-01'),
                    coalesce(max({budatExpr}), date '1900-01-01')
                )::timestamp as latest_mseg_cpudt
                from erpextracts.mseg_archive m
            ),
            feed_error_summary as (
                select count(*) as total_feed_errors
                from erpextracts.feed_errors
            ),
            pending_raw as (
                select
                    (select count(*) from erpextracts.raw_ekes where coalesce(raw_processed,false) = false) +
                    (select count(*) from erpextracts.raw_ekpo where coalesce(raw_processed,false) = false) +
                    (select count(*) from erpextracts.raw_kna1 where coalesce(raw_processed,false) = false) +
                    (select count(*) from erpextracts.raw_lfa1 where coalesce(raw_processed,false) = false) +
                    (select count(*) from erpextracts.raw_likp where coalesce(raw_processed,false) = false) +
                    (select count(*) from erpextracts.raw_marc where coalesce(raw_processed,false) = false) +
                    (select count(*) from erpextracts.raw_mard where coalesce(raw_processed,false) = false) +
                    (select count(*) from erpextracts.raw_maritc where coalesce(raw_processed,false) = false) +
                    (select count(*) from erpextracts.raw_marm where coalesce(raw_processed,false) = false) +
                    (select count(*) from erpextracts.raw_mbew where coalesce(raw_processed,false) = false) +
                    (select count(*) from erpextracts.raw_mseg where coalesce(raw_processed,false) = false) as pending_raw_rows
            )
            select
                coalesce(i.daily_import_status, 'Unknown') as daily_import_status,
                coalesce(e.daily_export_status, 'Unknown') as daily_export_status,
                i.last_import_at,
                e.last_export_at,
                nullif(m.latest_mseg_cpudt, timestamp '1900-01-01 00:00:00') as latest_mseg_cpudt,
                f.total_feed_errors,
                p.pending_raw_rows
            from import_status i
            cross join export_status e
            cross join latest_mseg m
            cross join feed_error_summary f
            cross join pending_raw p;";

        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        if (await reader.ReadAsync())
        {
            return new HealthSummary
            {
                DailyImportStatus = reader["daily_import_status"]?.ToString() ?? "Unknown",
                DailyExportStatus = reader["daily_export_status"]?.ToString() ?? "Unknown",
                LastImportAt = reader["last_import_at"] as DateTime?,
                LastExportAt = reader["last_export_at"] as DateTime?,
                LatestMsegDate = reader["latest_mseg_cpudt"] as DateTime?,
                TotalFeedErrors = TryGetInt(reader["total_feed_errors"]),
                PendingRawRows = TryGetInt(reader["pending_raw_rows"])
            };
        }
        return new HealthSummary();
    }

    private async Task<PortalStats> GetStatsAsync(NpgsqlConnection conn)
    {
        const string sql = @"
            select
                (select count(*) from erpextracts.mseg_archive) as incoming_count,
                ((select count(*) from erpextracts.receipt_feed_archive)
                + (select count(*) from erpextracts.shipment_feed_archive)
                + (select count(*) from erpextracts.adjustment_feed_archive)
                + (select count(*) from erpextracts.scrap_feed_archive)
                + (select count(*) from erpextracts.production_issue_feed_archive)
                + (select count(*) from erpextracts.production_completion_feed_archive)
                + (select count(*) from erpextracts.part_number_change_feed_archive)) as outbound_count,
                (select count(*) from erpextracts.balance_feed_archive) as balance_count,
                (select count(*) from erpextracts.storage_locations) as location_count;";

        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        if (await reader.ReadAsync())
        {
            return new PortalStats
            {
                IncomingCount = TryGetInt(reader["incoming_count"]),
                OutboundCount = TryGetInt(reader["outbound_count"]),
                BalanceCount = TryGetInt(reader["balance_count"]),
                LocationCount = TryGetInt(reader["location_count"])
            };
        }
        return new PortalStats();
    }

    private async Task<List<string>> GetPlantsAsync(NpgsqlConnection conn)
    {
        const string sql = @"select distinct plant from erpextracts.storage_locations order by plant;";
        var items = new List<string>();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var plant = reader[0]?.ToString();
            if (!string.IsNullOrWhiteSpace(plant)) items.Add(plant);
        }
        return items;
    }

    private static async Task<List<Dictionary<string, object?>>> QueryToDictionaryListAsync(NpgsqlConnection conn, string sql, params NpgsqlParameter[] parameters)
    {
        var rows = new List<Dictionary<string, object?>>();
        await using var cmd = new NpgsqlCommand(sql, conn);
        if (parameters.Length > 0) cmd.Parameters.AddRange(parameters);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var row = new Dictionary<string, object?>();
            for (var i = 0; i < reader.FieldCount; i++)
            {
                row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            }
            rows.Add(row);
        }
        return rows;
    }

    private static int TryGetInt(object? value)
    {
        if (value == null || value == DBNull.Value) return 0;
        if (value is int i) return i;
        if (value is long l) return (int)l;
        return int.TryParse(value.ToString(), out var parsed) ? parsed : 0;
    }

    private static decimal TryGetDecimal(object? value)
    {
        if (value == null || value == DBNull.Value) return 0m;
        if (value is decimal d) return d;
        if (value is double db) return (decimal)db;
        return decimal.TryParse(value.ToString(), out var parsed) ? parsed : 0m;
    }

    private static DateTime? TryGetDateTime(object? value)
    {
        if (value == null || value == DBNull.Value) return null;
        if (value is DateTime dt) return dt;
        return DateTime.TryParse(value.ToString(), out var parsed) ? parsed : null;
    }
}
