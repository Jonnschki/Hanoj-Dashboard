using FluentAssertions;
using LifeDashboard.Core.Digest;
using LifeDashboard.Core.Domain;
using LifeDashboard.Web.Mail;
using LifeDashboard.Web.Security;
using LifeDashboard.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MimeKit;
using Xunit;

namespace LifeDashboard.Web.Tests;

/// <summary>Merkt sich verschickte Mails statt sie zu senden.</summary>
internal sealed record SentMail(string Subject, string From, string To, string TextBody, string HtmlBody);

internal sealed class RecordingMailTransport : IMailTransport
{
    private readonly Lock _lock = new();
    private readonly List<SentMail> _sent = [];

    public IReadOnlyList<SentMail> Sent
    {
        get
        {
            lock (_lock)
            {
                return [.. _sent];
            }
        }
    }

    public Exception? Fail { get; set; }

    public Task SendAsync(SmtpSettings smtp, MimeMessage message, CancellationToken ct)
    {
        if (Fail is not null)
        {
            throw Fail;
        }

        lock (_lock)
        {
            _sent.Add(new SentMail(message.Subject ?? string.Empty, message.From.Mailboxes.Single().Address, message.To.Mailboxes.Single().Address, message.TextBody ?? string.Empty, message.HtmlBody ?? string.Empty));
        }

        return Task.CompletedTask;
    }
}

public sealed class MailTests : IDisposable
{
    private readonly RecordingMailTransport transport = new();
    private readonly DashboardFactory factory;

    public MailTests()
    {
        factory = new DashboardFactory
        {
            PublicBaseUrl = "https://dashboard.example",
            TestServices = services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IMailTransport>(transport));
                UseBotMailbox(services);
            },
        };
    }

    public void Dispose() => factory.Dispose();

    /// <summary>Bot-Postfach wie aus der .env (MAIL_*).</summary>
    internal static void UseBotMailbox(IServiceCollection services) => services.Configure<MailOptions>(o =>
    {
        o.Host = "smtp.gmail.com";
        o.Port = 587;
        o.UserName = "bot@example.com";
        o.Password = "abcd efgh ijkl mnop";
    });

    [Theory]
    [InlineData("ich@example.at", true)]
    [InlineData("vorname.nachname+digest@mail.example.com", true)]
    [InlineData("kein-at.example.com", false)]
    [InlineData("ich@localhost", false)]
    [InlineData("Ich <ich@example.at>", false)]
    [InlineData("ich @example.at", false)]
    [InlineData("", false)]
    public void Only_plain_addresses_are_accepted(string address, bool valid) => OneTimeToken.IsAddress(address).Should().Be(valid);

    [Fact]
    public void Bot_mailbox_from_configuration_needs_host_and_address()
    {
        new MailOptions().ToSettings().Should().BeNull("nicht eingerichtet");
        new MailOptions { Host = "smtp.gmail.com", UserName = "kein-postfach" }.ToSettings().Should().BeNull();
        new MailOptions { Host = "smtp.gmail.com", Port = 0, UserName = "bot@example.com" }.ToSettings().Should().BeNull();

        new MailOptions { Host = " smtp.gmail.com ", Port = 465, UserName = "bot@example.com", Password = "abcd efgh ijkl mnop", FromName = "Mein Bot" }
            .ToSettings().Should().Be(new SmtpSettings("smtp.gmail.com", 465, "bot@example.com", "abcdefghijklmnop", "Mein Bot"));
        new MailOptions { Host = "smtp.gmail.com", UserName = "bot@example.com" }.ToSettings()!.FromName.Should().Be("Life Dashboard");
    }

    [Fact]
    public async Task Without_bot_mailbox_nothing_is_sent_and_the_admin_hint_names_the_env_settings()
    {
        using var plain = new DashboardFactory { TestServices = services => services.Replace(ServiceDescriptor.Singleton<IMailTransport>(transport)) };
        var mail = plain.UserServices().GetRequiredService<MailService>();

        var result = await mail.SendTestAsync();

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("MAIL_HOST");
        (await mail.GetStatusAsync()).IsReady.Should().BeFalse();
        transport.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task Test_mail_goes_from_the_bot_to_the_account_address()
    {
        var mail = factory.UserServices().GetRequiredService<MailService>();

        (await mail.SendTestAsync()).IsSuccess.Should().BeTrue();

        var sent = transport.Sent.Should().ContainSingle().Subject;
        sent.To.Should().Be(DashboardFactory.AdminEmail);
        sent.From.Should().Be("bot@example.com");
    }

    [Fact]
    public async Task Rejected_login_at_the_bot_mailbox_gives_a_helpful_message()
    {
        var mail = factory.UserServices().GetRequiredService<MailService>();
        transport.Fail = new MailKit.Security.AuthenticationException("535 bad credentials");

        var result = await mail.SendTestAsync();

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("App-Passwort").And.Contain("POP3/IMAP");
    }

    [Fact]
    public async Task Every_attempt_lands_in_the_mail_log_with_the_server_answer()
    {
        var mail = factory.UserServices().GetRequiredService<MailService>();
        var log = factory.Services.GetRequiredService<MailLog>();

        await mail.SendTestAsync();
        transport.Fail = new MailKit.Security.AuthenticationException("535 Authentication credentials invalid");
        await mail.SendTestAsync();

        var entries = await log.LatestAsync();
        entries.Should().HaveCount(2);
        var failed = entries[0];
        failed.Status.Should().Be(MailLog.Failed);
        failed.Error.Should().Contain("535 Authentication credentials invalid");
        failed.Recipient.Should().Be(DashboardFactory.AdminEmail);
        failed.Server.Should().Be("smtp.gmail.com:587 als bot@example.com").And.NotContain("abcd", "nie das Passwort");
        entries[1].Status.Should().Be(MailLog.Sent);
        entries[1].Kind.Should().Be("Test");
        entries[1].Subject.Should().Be("Testnachricht vom Life Dashboard");
    }

    [Fact]
    public async Task Without_bot_mailbox_the_attempt_is_logged_as_not_configured()
    {
        using var plain = new DashboardFactory();
        await plain.UserServices().GetRequiredService<MailService>().SendTestAsync();

        (await plain.Services.GetRequiredService<MailLog>().LatestAsync()).Should().ContainSingle()
            .Which.Status.Should().Be(MailLog.NotConfigured);
    }

    [Fact]
    public async Task Only_admins_see_the_mail_log()
    {
        _ = factory.Services;
        var accounts = factory.Services.GetRequiredService<LifeDashboard.Web.Users.AccountStore>();
        accounts.TryAdd(new LifeDashboard.Web.Users.Account(
            Guid.NewGuid().ToString("N"), "nutzer@example.at", PasswordHash.Create(DashboardFactory.Password, iterations: 1000),
            LifeDashboard.Web.Users.AccountRole.User, EmailConfirmed: true, DateTimeOffset.UtcNow)).Should().BeTrue();

        var admin = await (await factory.SignedInClientAsync()).GetStringAsync("/einstellungen");
        var user = await (await factory.SignedInClientAsync("nutzer@example.at")).GetStringAsync("/einstellungen");

        admin.Should().Contain("Mail-Protokoll");
        user.Should().NotContain("Mail-Protokoll").And.Contain("E-Mail-Bot");
    }

    [Fact]
    public void Digest_mail_encodes_feed_content_and_links_only_web_addresses()
    {
        var evil = new NewsItem("<script>alert(1)</script> Zinsen", null, new Uri("javascript:alert(1)"), "Feed & Co", NewsRegion.International, NewsCategory.Economy, DateTimeOffset.UnixEpoch);
        var good = new NewsItem("Fed senkt Zinsen", null, new Uri("https://news.example/fed"), "Bloomberg", NewsRegion.International, NewsCategory.Economy, DateTimeOffset.UnixEpoch);
        var content = new DigestContent(
            new DailyDigest(new DateOnly(2026, 12, 8), [], [], null),
            [],
            [new NewsStory(evil, [evil], 1), new NewsStory(good, [good], 1)],
            "Demo") { SportLine = "Sport: 2/3 diese Woche" };

        var mail = MailTemplates.Digest(content, "Digest · 06:30", new Uri("https://dashboard.example/"));

        mail.Html.Should().NotContain("<script>").And.Contain("&lt;script&gt;").And.NotContain("javascript:").And.Contain("Feed &amp; Co");
        mail.Html.Should().Contain("href=\"https://news.example/fed\"").And.Contain("https://dashboard.example/digest");
        mail.Text.Should().Contain("Fed senkt Zinsen (Bloomberg)").And.Contain("Sport: 2/3 diese Woche").And.Contain("Keine Termine.");
    }
}
