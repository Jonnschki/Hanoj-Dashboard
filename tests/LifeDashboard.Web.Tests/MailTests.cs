using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Digest;
using LifeDashboard.Core.Domain;
using LifeDashboard.Core.InMemory;
using LifeDashboard.Web.Mail;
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
    public List<SentMail> Sent { get; } = [];

    public Exception? Fail { get; set; }

    public Task SendAsync(SmtpSettings smtp, MimeMessage message, CancellationToken ct)
    {
        if (Fail is not null)
        {
            throw Fail;
        }

        Sent.Add(new SentMail(message.Subject ?? string.Empty, message.From.Mailboxes.Single().Address, message.To.Mailboxes.Single().Address, message.TextBody ?? string.Empty, message.HtmlBody ?? string.Empty));
        return Task.CompletedTask;
    }
}

public sealed partial class MailTests : IDisposable
{
    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;

        public TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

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

    [GeneratedRegex(@"email/bestaetigen\?token=[A-Za-z0-9_\-]+")]
    private static partial Regex ConfirmLink();

    private Task<MailService> WithBotMailboxAsync() => Task.FromResult(factory.Services.GetRequiredService<MailService>());

    [Theory]
    [InlineData("ich@example.at", true)]
    [InlineData("vorname.nachname+digest@mail.example.com", true)]
    [InlineData("kein-at.example.com", false)]
    [InlineData("ich@localhost", false)]
    [InlineData("Ich <ich@example.at>", false)]
    [InlineData("ich @example.at", false)]
    [InlineData("", false)]
    public void Only_plain_addresses_are_accepted(string address, bool valid) => MailStore.IsAddress(address).Should().Be(valid);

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
        var mail = plain.Services.GetRequiredService<MailService>();

        var result = await mail.SendConfirmationAsync("ich@example.at", new Uri("http://localhost/"));

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("MAIL_HOST");
        transport.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task Confirmation_link_works_once_and_only_within_24_hours()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 8, 8, 0, 0, TimeSpan.Zero));
        var store = new MailStore(new InMemorySecureTokenStore(), clock);

        var token = (await store.StartConfirmationAsync("ich@example.at")).Value;
        (await store.ConfirmAsync("falsch")).IsFailure.Should().BeTrue();
        (await store.ConfirmAsync(token)).Value.Should().Be("ich@example.at");
        (await store.GetRecipientAsync())!.Confirmed.Should().BeTrue();
        (await store.ConfirmAsync(token)).IsFailure.Should().BeTrue("ein Link funktioniert nur einmal");

        var late = (await store.StartConfirmationAsync("neu@example.at")).Value;
        (await store.GetRecipientAsync())!.Confirmed.Should().BeFalse("neue Adresse muss neu bestätigt werden");
        clock.UtcNow = clock.UtcNow.AddHours(25);
        (await store.ConfirmAsync(late)).IsFailure.Should().BeTrue("abgelaufen");
    }

    [Fact]
    public async Task Nothing_but_the_confirmation_is_sent_before_the_address_is_confirmed()
    {
        var mail = await WithBotMailboxAsync();

        (await mail.SendTestAsync()).IsFailure.Should().BeTrue();
        (await mail.SendConfirmationAsync("ich@example.at", new Uri("http://localhost/"))).IsSuccess.Should().BeTrue();
        (await mail.SendTestAsync()).IsFailure.Should().BeTrue();

        var confirmation = transport.Sent.Should().ContainSingle().Subject;
        confirmation.To.Should().Be("ich@example.at");
        confirmation.From.Should().Be("bot@example.com");
        confirmation.TextBody.Should().Contain("https://dashboard.example/email/bestaetigen?token=", "Links gehen auf die feste Adresse");
    }

    [Fact]
    public async Task Link_from_the_mail_confirms_the_address_for_the_signed_in_user()
    {
        var mail = await WithBotMailboxAsync();
        await mail.SendConfirmationAsync("ich@example.at", new Uri("http://localhost/"));
        var link = ConfirmLink().Match(transport.Sent.Single().TextBody).Value;

        (await factory.Client().GetAsync("/" + link)).Headers.Location!.ToString().Should().Contain("/login", "nur nach Login");
        var client = await factory.SignedInClientAsync();
        var response = await client.GetAsync("/" + link);

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Uri.UnescapeDataString(response.Headers.Location!.ToString()).Should().Contain("E-Mail-Adresse bestätigt");
        (await mail.GetStatusAsync()).IsReady.Should().BeTrue();
        (await mail.SendTestAsync()).IsSuccess.Should().BeTrue();
        transport.Sent.Should().HaveCount(2);
    }

    [Fact]
    public async Task Rejected_login_at_the_bot_mailbox_gives_a_helpful_message()
    {
        var mail = await WithBotMailboxAsync();
        transport.Fail = new MailKit.Security.AuthenticationException("535 bad credentials");

        var result = await mail.SendConfirmationAsync("ich@example.at", new Uri("http://localhost/"));

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("App-Passwort");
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
