using System.Text.Json;
using LifeDashboard.Core.Abstractions;

namespace LifeDashboard.Web.Push;

/// <summary>Ein Push-Abo eines Geräts (aus PushSubscription.toJSON() im Browser).</summary>
public sealed record PushSubscriptionInfo(string Endpoint, string P256dh, string Auth, string Device, DateTimeOffset CreatedUtc);

/// <summary>
/// Push-Abos und VAPID-Schlüssel im verschlüsselten Token-Speicher (secrets.dat): Endpunkt und Schlüssel eines Abos
/// erlauben das Senden an das Gerät und sind deshalb wie Tokens zu behandeln.
/// </summary>
public sealed class PushSubscriptionStore(ISecureTokenStore store)
{
    internal const string SubscriptionsKey = "web.push.subscriptions";
    internal const string VapidKey = "web.push.vapid";

    /// <summary>Höchstzahl Geräte (ein Benutzer: Handy, Tablet, PCs).</summary>
    public const int MaxSubscriptions = 10;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim gate = new(1, 1);

    /// <summary>VAPID-Schlüssel; beim ersten Aufruf erzeugt und gespeichert.</summary>
    public async Task<VapidKeys> GetVapidKeysAsync()
    {
        await gate.WaitAsync();
        try
        {
            var stored = await store.GetAsync(VapidKey);
            if (stored is not null && JsonSerializer.Deserialize<VapidKeys>(stored, Json) is { } keys)
            {
                return keys;
            }

            var created = VapidKeys.Create();
            await store.SetAsync(VapidKey, JsonSerializer.Serialize(created, Json));
            return created;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<IReadOnlyList<PushSubscriptionInfo>> GetAllAsync()
    {
        await gate.WaitAsync();
        try
        {
            return await ReadAsync();
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Fügt ein Abo hinzu oder ersetzt das mit gleichem Endpunkt. Das älteste fällt weg, wenn es zu viele sind.</summary>
    public async Task AddAsync(PushSubscriptionInfo subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        await gate.WaitAsync();
        try
        {
            var list = (await ReadAsync()).Where(s => s.Endpoint != subscription.Endpoint).ToList();
            list.Add(subscription);
            await WriteAsync(list.OrderByDescending(s => s.CreatedUtc).Take(MaxSubscriptions).ToList());
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<bool> RemoveAsync(string endpoint)
    {
        await gate.WaitAsync();
        try
        {
            var list = (await ReadAsync()).ToList();
            var removed = list.RemoveAll(s => s.Endpoint == endpoint) > 0;
            if (removed)
            {
                await WriteAsync(list);
            }

            return removed;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<IReadOnlyList<PushSubscriptionInfo>> ReadAsync()
    {
        var stored = await store.GetAsync(SubscriptionsKey);
        return stored is null ? [] : JsonSerializer.Deserialize<List<PushSubscriptionInfo>>(stored, Json) ?? [];
    }

    private Task WriteAsync(IReadOnlyList<PushSubscriptionInfo> list) => list.Count == 0
        ? store.RemoveAsync(SubscriptionsKey)
        : store.SetAsync(SubscriptionsKey, JsonSerializer.Serialize(list, Json));
}
