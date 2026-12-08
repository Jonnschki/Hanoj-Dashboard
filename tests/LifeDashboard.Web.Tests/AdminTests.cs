using System.Net;
using FluentAssertions;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Infrastructure.Strava;
using LifeDashboard.Web.Security;
using LifeDashboard.Web.Users;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LifeDashboard.Web.Tests;

/// <summary>Benutzerverwaltung: nur Admins, sperren meldet ab, löschen entfernt alle Daten, kein Selbst-Aussperren.</summary>
public sealed class AdminTests : IDisposable
{
    private const string UserEmail = "nutzer@example.at";

    private readonly DashboardFactory factory = new();

    public void Dispose() => factory.Dispose();

    private AccountStore Accounts => factory.Services.GetRequiredService<AccountStore>();

    private AccountAdminService Admin => factory.Services.GetRequiredService<AccountAdminService>();

    private Account AdminAccount => Accounts.FindByEmail(DashboardFactory.AdminEmail)!;

    private Account AddUser(string email = UserEmail)
    {
        _ = factory.Services;
        var account = new Account(
            Guid.NewGuid().ToString("N"), email, PasswordHash.Create(DashboardFactory.Password, iterations: 1000),
            AccountRole.User, EmailConfirmed: true, DateTimeOffset.UtcNow);
        Accounts.TryAdd(account).Should().BeTrue();
        return account;
    }

    private static string Html(string body) => WebUtility.HtmlDecode(body);

    [Fact]
    public async Task Only_admins_open_the_user_list()
    {
        AddUser();

        var admin = Html(await (await factory.SignedInClientAsync()).GetStringAsync("/admin/benutzer"));
        var user = Html(await (await factory.SignedInClientAsync(UserEmail)).GetStringAsync("/admin/benutzer"));
        var userHome = Html(await (await factory.SignedInClientAsync(UserEmail)).GetStringAsync("/"));

        admin.Should().Contain(UserEmail).And.Contain("Sperren").And.Contain("2 Konten");
        user.Should().Contain("Kein Zugriff").And.NotContain("2 Konten");
        userHome.Should().NotContain("admin/benutzer", "Link nur für Admins");
        (await factory.Client().GetAsync("/admin/benutzer")).StatusCode.Should().Be(HttpStatusCode.Redirect, "ohne Anmeldung zum Login");
    }

    [Fact]
    public async Task Blocking_logs_the_account_out_everywhere_until_unblocked()
    {
        var target = AddUser();
        var session = await factory.SignedInClientAsync(UserEmail);
        factory.UserServices(UserEmail).Should().NotBeNull();

        (await Admin.SetBlockedAsync(AdminAccount, target.Id, blocked: true)).IsSuccess.Should().BeTrue();

        (await session.GetAsync("/")).StatusCode.Should().Be(HttpStatusCode.Redirect, "laufende Anmeldung endet sofort");
        Html(await (await DashboardFactory.PostLoginAsync(factory.Client(), DashboardFactory.Password, email: UserEmail)).Content.ReadAsStringAsync())
            .Should().Contain("gesperrt");
        factory.Services.GetRequiredService<UserDirectory>().Active().Select(a => a.Account.Id).Should().NotContain(target.Id, "kein Digest/Strava mehr");
        var stale = () => factory.Services.GetRequiredService<UserDirectory>().For(target);
        stale.Should().Throw<InvalidOperationException>("ein zwischengespeichertes Konto bekommt keine Dienste mehr");

        (await Admin.SetBlockedAsync(AdminAccount, target.Id, blocked: false)).IsSuccess.Should().BeTrue();
        await factory.SignedInClientAsync(UserEmail);
    }

    [Fact]
    public async Task Deleting_removes_the_account_and_all_its_data()
    {
        var target = AddUser();
        await factory.UserServices(UserEmail).GetRequiredService<StravaCredentialStore>().SaveAsync("424242", new string('c', 40));
        var directory = factory.Services.GetRequiredService<DataLocation>().UserDirectory(target.Id);
        Directory.Exists(directory).Should().BeTrue();

        (await Admin.DeleteAsync(AdminAccount, target.Id)).IsSuccess.Should().BeTrue();

        Accounts.Find(target.Id).Should().BeNull();
        Directory.Exists(directory).Should().BeFalse();
        (await DashboardFactory.PostLoginAsync(factory.Client(), DashboardFactory.Password, email: UserEmail)).StatusCode.Should().Be(HttpStatusCode.OK, "kein Login mehr");
        (await Admin.DeleteAsync(AdminAccount, target.Id)).IsFailure.Should().BeTrue("schon weg");
    }

    [Fact]
    public async Task Admins_cannot_lock_themselves_out_and_users_cannot_manage()
    {
        var user = AddUser();

        (await Admin.SetBlockedAsync(AdminAccount, AdminAccount.Id, blocked: true)).IsFailure.Should().BeTrue();
        (await Admin.DeleteAsync(AdminAccount, AdminAccount.Id)).IsFailure.Should().BeTrue();
        (await Admin.DeleteAsync(user, AdminAccount.Id)).IsFailure.Should().BeTrue("nur Admins");
        (await Admin.SetBlockedAsync(null, user.Id, blocked: true)).IsFailure.Should().BeTrue();
        (await Admin.SetBlockedAsync(AdminAccount, "gibt-es-nicht", blocked: true)).IsFailure.Should().BeTrue();

        Accounts.Find(AdminAccount.Id)!.IsActive.Should().BeTrue();
        Accounts.Find(user.Id)!.IsActive.Should().BeTrue();
    }
}
