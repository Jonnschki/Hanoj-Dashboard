using LifeDashboard.Web.Services;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Domain;

namespace LifeDashboard.Web.Export;

/// <summary>
/// Export als Download (die App speichert per Dateidialog, der Browser lädt die Datei herunter).
/// Gleiche Inhalte und Zeiträume wie in der App: Termine −30/+60 Tage, Sport 12 Monate, Sync-Protokoll des letzten Laufs.
/// </summary>
public static class ExportEndpoints
{
    private const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static IEndpointRouteBuilder MapExports(this IEndpointRouteBuilder app)
    {
        app.MapGet("/export/termine.xlsx", (SyncCoordinator sync, IEnumerable<IExportService> exporters, IClock clock, CancellationToken ct)
            => EventsAsync(sync, Pick(exporters, ExportFormat.Xlsx), clock, ct));
        app.MapGet("/export/termine.csv", (SyncCoordinator sync, IEnumerable<IExportService> exporters, IClock clock, CancellationToken ct)
            => EventsAsync(sync, Pick(exporters, ExportFormat.Csv), clock, ct));
        app.MapGet("/export/sport.xlsx", SportAsync);
        app.MapGet("/export/sync-protokoll.xlsx", SyncLogAsync);
        return app;
    }

    private static async Task<IResult> EventsAsync(SyncCoordinator sync, IExportService exporter, IClock clock, CancellationToken ct)
    {
        var events = await sync.GetEventsAsync(DateRange.Around(clock.UtcNow, TimeSpan.FromDays(30), TimeSpan.FromDays(60)), ct);
        return await FileAsync("Termine", exporter, clock, (e, s) => e.ExportEventsAsync(events.Select(x => x.Event), s, ct));
    }

    private static async Task<IResult> SportAsync(IActivityProvider activities, IEnumerable<IExportService> exporters, IClock clock, Accounts.SportAccess access, CancellationToken ct)
    {
        var status = await access.GetStatusAsync();
        if (!Accounts.SportAccess.IsUnlocked(status))
        {
            return Message(Accounts.SportAccess.LockedMessage(status));
        }

        var result = await activities.GetActivitiesAsync(clock.UtcNow.AddDays(-365), ct);
        if (result.IsFailure)
        {
            return Message(result.Error.Message);
        }

        return await FileAsync("Sport", Pick(exporters, ExportFormat.Xlsx), clock, (e, s) => e.ExportActivitiesAsync(result.Value, s, ct));
    }

    private static async Task<IResult> SyncLogAsync(SyncCoordinator sync, IEnumerable<IExportService> exporters, IClock clock, CancellationToken ct)
    {
        if (sync.LastReport is not { } report)
        {
            return Message("Noch kein Sync seit dem letzten Serverstart. Bitte zuerst einen Sync (oder Dry-Run) starten.");
        }

        return await FileAsync("SyncProtokoll", Pick(exporters, ExportFormat.Xlsx), clock, (e, s) => e.ExportSyncLogAsync(report.Log, s, ct));
    }

    private static IExportService Pick(IEnumerable<IExportService> exporters, ExportFormat format) => exporters.First(e => e.Format == format);

    private static async Task<IResult> FileAsync(string name, IExportService exporter, IClock clock, Func<IExportService, Stream, Task> write)
    {
        var stream = new MemoryStream();
        await write(exporter, stream);
        stream.Position = 0;
        var date = TimeZoneInfo.ConvertTime(clock.UtcNow, clock.LocalTimeZone).ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        var type = exporter.Format == ExportFormat.Xlsx ? XlsxType : "text/csv; charset=utf-8";
        return Results.File(stream, type, $"{name}_{date}{exporter.FileExtension}");
    }

    private static IResult Message(string text) => Results.Redirect($"/einstellungen?meldung={Uri.EscapeDataString(text)}");
}
