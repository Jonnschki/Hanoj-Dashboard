using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Todos;
using LifeDashboard.Infrastructure.Persistence;
using LifeDashboard.Web.Users;

namespace LifeDashboard.Web.Push;

/// <summary>
/// Erinnert jede Minute per Push an Aufgaben mit Uhrzeit, sobald sie fällig sind (verpasste bis zu 2 Stunden danach).
/// Räumt dabei einmal täglich erledigte Aufgaben auf, die älter als 30 Tage sind.
/// </summary>
public sealed class TodoReminderService(UserDirectory users, IClock clock, ILogger<TodoReminderService> logger) : BackgroundService
{
    private DateOnly _lastCleanUp;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Ein Fehler darf den Dienst (und damit die App) nicht beenden; nächste Minute neu versuchen.
                logger.LogWarning("Aufgaben-Erinnerungen fehlgeschlagen: {Type}", ex.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Prüft alle aktiven Konten. Liefert die Zahl der verschickten Erinnerungen.</summary>
    internal async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, clock.LocalTimeZone).Date);
        var cleanUp = today != _lastCleanUp;
        _lastCleanUp = today;
        var sent = 0;
        foreach (var (_, services) in users.Active())
        {
            try
            {
                var store = services.GetRequiredService<SqliteTodoStore>();
                if (cleanUp)
                {
                    await store.CleanUpAsync(now);
                }

                foreach (var todo in TodoAgenda.RemindersDue(await store.GetAllAsync(), now, clock.LocalTimeZone))
                {
                    // Erst merken, dann senden: lieber keine als doppelte Erinnerungen.
                    await store.MarkRemindedAsync(todo.Id);
                    var result = await services.GetRequiredService<WebPushSender>()
                        .SendAsync(new PushMessage("Aufgabe fällig", todo.Title, "/aufgaben", "todo-" + todo.Id), ct);
                    sent += result.Sent > 0 ? 1 : 0;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException or SQLite.SQLiteException)
            {
                logger.LogWarning("Aufgaben-Erinnerung für ein Konto fehlgeschlagen: {Type}", ex.GetType().Name);
            }
        }

        return sent;
    }
}
