using System.Text.Json;
using LifeDashboard.Core.Abstractions;
using Microsoft.AspNetCore.DataProtection;

namespace LifeDashboard.Web.Security;

/// <summary>
/// Sicherer Speicher der Web-App (Ersatz für MAUI SecureStorage): OAuth-Tokens und geheime ICS-Links liegen
/// verschlüsselt (ASP.NET Data Protection, AES-256) in einer eigenen Datei, nie in SQLite und nie im Log.
/// Die Schlüssel liegen im Datenordner (Unterordner <c>keys</c>).
/// </summary>
public sealed class FileSecureTokenStore : ISecureTokenStore
{
    private readonly string _path;
    private readonly IDataProtector _protector;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Dictionary<string, string>? _values;

    public FileSecureTokenStore(IDataProtectionProvider protection, string path)
    {
        ArgumentNullException.ThrowIfNull(protection);
        _protector = protection.CreateProtector("LifeDashboard.SecureTokenStore.v1");
        _path = path;
    }

    public async Task<string?> GetAsync(string key)
    {
        await _gate.WaitAsync();
        try
        {
            return (await LoadAsync()).GetValueOrDefault(key);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SetAsync(string key, string value)
    {
        await _gate.WaitAsync();
        try
        {
            var values = await LoadAsync();
            values[key] = value;
            await SaveAsync(values);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RemoveAsync(string key)
    {
        await _gate.WaitAsync();
        try
        {
            var values = await LoadAsync();
            if (values.Remove(key))
            {
                await SaveAsync(values);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Dictionary<string, string>> LoadAsync()
    {
        if (_values is not null)
        {
            return _values;
        }

        if (!File.Exists(_path))
        {
            return _values = new(StringComparer.Ordinal);
        }

        var cipher = await File.ReadAllTextAsync(_path);
        var json = _protector.Unprotect(cipher.Trim()); // wirft bei fremdem/verlorenem Schlüssel – bewusst laut
        return _values = JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new(StringComparer.Ordinal);
    }

    private async Task SaveAsync(Dictionary<string, string> values)
    {
        var cipher = _protector.Protect(JsonSerializer.Serialize(values));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);

        // Erst in eine Temp-Datei schreiben, dann ersetzen: ein Absturz mittendrin hinterlässt keine halbe Datei.
        var temp = _path + ".tmp";
        await File.WriteAllTextAsync(temp, cipher);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        File.Move(temp, _path, overwrite: true);
        _values = values;
    }
}
