using System.Collections.Concurrent;
using LifeDashboard.Core.Common;
using LifeDashboard.Web.Mail;
using LifeDashboard.Web.Security;

namespace LifeDashboard.Web.Users;

/// <summary>
/// Konten: offene Registrierung mit Bestätigungsmail, Login, Passwort vergessen.
/// Antworten verraten nicht, ob es zu einer Adresse ein Konto gibt.
/// </summary>
public sealed class AccountService(AccountStore accounts, MailSender mail, LoginThrottle throttle, TimeProvider time, ILogger<AccountService> logger)
{
    public const int MinPasswordLength = 10;
    public const int MaxPasswordLength = 200;

    /// <summary>So lange gilt der Link zum Bestätigen eines neuen Kontos.</summary>
    public static readonly TimeSpan ConfirmationLifetime = TimeSpan.FromHours(24);

    /// <summary>So lange gilt der Link zum Zurücksetzen des Passworts.</summary>
    public static readonly TimeSpan ResetLifetime = TimeSpan.FromHours(1);

    /// <summary>Höchstens eine Konto-Mail je Art und Adresse in dieser Zeit (sonst könnte man fremde Postfächer zumüllen).</summary>
    public static readonly TimeSpan MailCooldown = TimeSpan.FromMinutes(2);

    // Zum Zeitausgleich bei unbekannten Adressen (Prüfung dauert gleich lang wie bei echten Konten).
    private static readonly Lazy<string> DummyHash = new(() => PasswordHash.Create(OneTimeToken.New()));

    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastMail = new(StringComparer.Ordinal);

    /// <summary>Kann registriert werden? Ohne Bot-Postfach kommt keine Bestätigungsmail an.</summary>
    public bool RegistrationOpen => mail.Smtp is not null;

    public static string? PasswordProblem(string? password) => password switch
    {
        null or { Length: < MinPasswordLength } => $"Das Passwort braucht mindestens {MinPasswordLength} Zeichen.",
        { Length: > MaxPasswordLength } => $"Das Passwort darf höchstens {MaxPasswordLength} Zeichen haben.",
        _ => null,
    };

    /// <summary>
    /// Neues Konto anlegen und Bestätigungslink schicken. Gibt es die Adresse schon, bekommt deren Besitzer
    /// stattdessen einen Hinweis. Die Antwort ist in beiden Fällen gleich.
    /// </summary>
    public async Task<Result> RegisterAsync(string? email, string? password, Uri requestBase, CancellationToken ct = default)
    {
        var address = Account.Normalize(email);
        if (!OneTimeToken.IsAddress(address))
        {
            return Failure("Bitte eine gültige E-Mail-Adresse eingeben.");
        }

        if (PasswordProblem(password) is { } problem)
        {
            return Failure(problem);
        }

        if (!RegistrationOpen)
        {
            return Failure("Registrieren geht gerade nicht: Der E-Mail-Bot ist am Server noch nicht eingerichtet.");
        }

        var baseUri = mail.BaseUri(requestBase);
        var existing = accounts.FindByEmail(address);
        if (existing is { EmailConfirmed: true })
        {
            if (TryStartMail("exists", address))
            {
                await mail.SendAsync(address, MailTemplates.AlreadyRegistered(new Uri(baseUri, "login"), new Uri(baseUri, "passwort-vergessen")), "Schon registriert", ct).ConfigureAwait(false);
            }

            return Result.Success();
        }

        var token = OneTimeToken.New();
        var hash = PasswordHash.Create(password!);
        var expires = time.GetUtcNow() + ConfirmationLifetime;
        Account account;
        if (existing is null)
        {
            account = new Account(Guid.NewGuid().ToString("N"), address, hash, AccountRole.User, EmailConfirmed: false, time.GetUtcNow(),
                ConfirmTokenHash: OneTimeToken.Hash(token), ConfirmExpiresUtc: expires);
            if (!accounts.TryAdd(account))
            {
                return Result.Success(); // gleichzeitig angelegt
            }

            logger.LogInformation("Neues Konto registriert (unbestätigt)");
        }
        else
        {
            // Noch unbestätigt: neuer Versuch ersetzt Passwort und Link (der Besitzer der Adresse bestätigt erst).
            if (!TryStartMail("confirm", address))
            {
                return Result.Success();
            }

            account = accounts.Update(existing.Id, a => a with { PasswordHash = hash, ConfirmTokenHash = OneTimeToken.Hash(token), ConfirmExpiresUtc = expires }) ?? existing;
            return await SendConfirmationAsync(account, token, baseUri, ct).ConfigureAwait(false);
        }

        TryStartMail("confirm", address);
        return await SendConfirmationAsync(account, token, baseUri, ct).ConfigureAwait(false);
    }

    private async Task<Result> SendConfirmationAsync(Account account, string token, Uri baseUri, CancellationToken ct)
    {
        var link = new Uri(baseUri, $"konto/bestaetigen?id={account.Id}&token={Uri.EscapeDataString(token)}");
        var sent = await mail.SendAsync(account.Email, MailTemplates.AccountConfirmation(link), "Konto bestätigen", ct).ConfigureAwait(false);
        return sent.IsSuccess ? Result.Success() : Failure("Die Bestätigungsmail konnte nicht verschickt werden. Bitte später noch einmal versuchen.");
    }

    /// <summary>Link aus der Bestätigungsmail einlösen. Funktioniert nur einmal.</summary>
    public Result Confirm(string? id, string? token)
    {
        if (accounts.Find(id) is not { } account)
        {
            return Failure("Dieser Bestätigungslink ist ungültig.");
        }

        if (account.EmailConfirmed)
        {
            return Result.Success();
        }

        if (!OneTimeToken.Matches(token, account.ConfirmTokenHash))
        {
            return Failure("Dieser Bestätigungslink ist ungültig (neuere Mail angefordert?).");
        }

        if (account.ConfirmExpiresUtc is not { } expires || time.GetUtcNow() > expires)
        {
            return Failure("Der Bestätigungslink ist abgelaufen. Bitte noch einmal registrieren, dann kommt ein neuer.");
        }

        accounts.Update(account.Id, a => a with { EmailConfirmed = true, ConfirmTokenHash = null, ConfirmExpiresUtc = null });
        logger.LogInformation("Konto bestätigt");
        return Result.Success();
    }

    /// <summary>Prüft Adresse und Passwort (mit Sperre nach Fehlversuchen).</summary>
    public Result<Account> SignIn(string? email, string? password)
    {
        var address = Account.Normalize(email);
        if (throttle.IsLocked(address, out var remaining))
        {
            return Result<Account>.Failure(new Error("login.locked", $"Zu viele Fehlversuche. Bitte in {Math.Ceiling(remaining.TotalMinutes)} Minuten erneut versuchen."));
        }

        var account = accounts.FindByEmail(address);
        if (!PasswordHash.Verify(password, account?.PasswordHash ?? DummyHash.Value) || account is null)
        {
            throttle.RegisterFailure(address);
            return Result<Account>.Failure(new Error("login.wrong", "E-Mail-Adresse oder Passwort falsch."));
        }

        // Ab hier ist das Passwort richtig: Details verraten nichts mehr an Fremde.
        if (account.Blocked)
        {
            return Result<Account>.Failure(new Error("login.blocked", "Dieses Konto ist gesperrt."));
        }

        if (!account.EmailConfirmed)
        {
            return Result<Account>.Failure(new Error("login.unconfirmed", "Bitte zuerst den Link in der Bestätigungsmail anklicken."));
        }

        throttle.Reset(address);
        return Result<Account>.Success(account);
    }

    /// <summary>Schickt einen Link zum Zurücksetzen, falls es ein Konto gibt. Antwort immer gleich.</summary>
    public async Task<Result> RequestPasswordResetAsync(string? email, Uri requestBase, CancellationToken ct = default)
    {
        var address = Account.Normalize(email);
        if (!OneTimeToken.IsAddress(address))
        {
            return Failure("Bitte eine gültige E-Mail-Adresse eingeben.");
        }

        if (mail.Smtp is null)
        {
            return Failure("Das geht gerade nicht: Der E-Mail-Bot ist am Server noch nicht eingerichtet.");
        }

        if (accounts.FindByEmail(address) is not { Blocked: false } account || !TryStartMail("reset", address))
        {
            return Result.Success();
        }

        var token = OneTimeToken.New();
        accounts.Update(account.Id, a => a with { ResetTokenHash = OneTimeToken.Hash(token), ResetExpiresUtc = time.GetUtcNow() + ResetLifetime });
        var link = new Uri(mail.BaseUri(requestBase), $"passwort/neu?id={account.Id}&token={Uri.EscapeDataString(token)}");
        await mail.SendAsync(account.Email, MailTemplates.PasswordReset(link), "Passwort zurücksetzen", ct).ConfigureAwait(false);
        return Result.Success();
    }

    /// <summary>Stimmt der Link zum Zurücksetzen (noch)?</summary>
    public bool ResetLinkValid(string? id, string? token)
        => accounts.Find(id) is { Blocked: false } account
           && OneTimeToken.Matches(token, account.ResetTokenHash)
           && account.ResetExpiresUtc is { } expires && time.GetUtcNow() <= expires;

    /// <summary>Neues Passwort über den Link setzen. Alle bisherigen Anmeldungen werden ungültig.</summary>
    public Result ResetPassword(string? id, string? token, string? password)
    {
        if (!ResetLinkValid(id, token))
        {
            return Failure("Der Link ist ungültig oder abgelaufen. Bitte unter „Passwort vergessen“ einen neuen anfordern.");
        }

        if (PasswordProblem(password) is { } problem)
        {
            return Failure(problem);
        }

        var hash = PasswordHash.Create(password!);
        var updated = accounts.Update(id!, a => a with
        {
            PasswordHash = hash,
            SessionVersion = a.SessionVersion + 1,
            EmailConfirmed = true, // der Link kam an die Adresse, sie ist damit bestätigt
            ConfirmTokenHash = null,
            ConfirmExpiresUtc = null,
            ResetTokenHash = null,
            ResetExpiresUtc = null,
        });
        throttle.Reset(updated?.Email ?? string.Empty);
        logger.LogInformation("Passwort über Link zurückgesetzt");
        return Result.Success();
    }

    private bool TryStartMail(string kind, string address)
    {
        var key = kind + ":" + address;
        var now = time.GetUtcNow();
        while (true)
        {
            if (_lastMail.TryGetValue(key, out var last))
            {
                if (now - last < MailCooldown)
                {
                    return false;
                }

                if (_lastMail.TryUpdate(key, now, last))
                {
                    return true;
                }
            }
            else if (_lastMail.TryAdd(key, now))
            {
                return true;
            }
        }
    }

    private static Result Failure(string message) => Result.Failure(new Error("account", message));
}
