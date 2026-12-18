using System.Net;
using LifeDashboard.Core.Abstractions;
using LifeDashboard.Core.Domain;
using LifeDashboard.Core.Todos;
using LifeDashboard.Infrastructure.Persistence;
using LifeDashboard.Web.Services;
using Microsoft.Extensions.DependencyInjection;

namespace LifeDashboard.Web.Tests;

public sealed class TodoCalendarTests(DashboardFactory factory) : IClassFixture<DashboardFactory>
{
    [Fact]
    public async Task Planning_a_task_creates_moves_and_removes_its_own_calendar_event()
    {
        var services = factory.UserServices();
        var planner = services.GetRequiredService<TodoCalendarService>();
        var store = services.GetRequiredService<SqliteTodoStore>();
        var sync = services.GetRequiredService<SyncCoordinator>();
        var clock = services.GetRequiredService<IClock>();
        var calendar = (await planner.GetWritableCalendarsAsync()).First();
        var tomorrow = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.UtcNow, clock.LocalTimeZone).Date).AddDays(1);
        var todo = TodoItem.Create("Steuer erledigen", null, null, clock.UtcNow).Value;
        await store.SaveAsync(todo);

        var planned = await planner.PlanAsync(todo, calendar.Id, tomorrow, new TimeOnly(10, 0), 45);

        planned.IsSuccess.Should().BeTrue(planned.IsFailure ? planned.Error.Message : null);
        var plan = planned.Value.Plan!;
        planned.Value.DueDate.Should().Be(tomorrow);
        (await store.FindAsync(todo.Id))!.Plan.Should().Be(plan);
        var created = await EventAsync(sync, plan);
        created!.Title.Should().Be("Steuer erledigen");
        created.Description.Should().Contain(TodoScheduling.NoteFooter);
        ((TimedSchedule)created.Schedule).EndUtc.Should().Be(plan.StartUtc.AddMinutes(45));

        var moved = await planner.PlanAsync(planned.Value, calendar.Id, tomorrow, new TimeOnly(15, 0), 30);
        moved.Value.Plan!.EventId.Should().Be(plan.EventId, "verschoben, nicht neu angelegt");
        ((TimedSchedule)(await EventAsync(sync, moved.Value.Plan))!.Schedule).StartUtc.Should().Be(moved.Value.Plan.StartUtc);

        await planner.CompleteAsync(moved.Value);
        (await EventAsync(sync, moved.Value.Plan)).Should().BeNull("erledigt vor dem Termin: die Zeit ist wieder frei");
        var done = await store.FindAsync(todo.Id);
        done!.IsDone.Should().BeTrue();
        done.Plan.Should().BeNull();
    }

    [Fact]
    public async Task Deleting_a_planned_task_deletes_the_upcoming_event()
    {
        var services = factory.UserServices();
        var planner = services.GetRequiredService<TodoCalendarService>();
        var store = services.GetRequiredService<SqliteTodoStore>();
        var clock = services.GetRequiredService<IClock>();
        var calendar = (await planner.GetWritableCalendarsAsync()).First();
        var todo = TodoItem.Create("Keller aufräumen", null, null, clock.UtcNow).Value;
        await store.SaveAsync(todo);
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.UtcNow, clock.LocalTimeZone).Date).AddDays(2);
        var planned = (await planner.PlanAsync(todo, calendar.Id, day, new TimeOnly(11, 0), 60)).Value;

        await planner.DeleteAsync(planned);

        (await store.FindAsync(todo.Id)).Should().BeNull();
        (await EventAsync(services.GetRequiredService<SyncCoordinator>(), planned.Plan!)).Should().BeNull();
        (await planner.PlanAsync(todo, null, day, new TimeOnly(9, 0), 30)).Error.Code.Should().Be("todo.plan");
    }

    [Fact]
    public async Task Task_subpages_render_for_the_signed_in_user()
    {
        var services = factory.UserServices();
        var store = services.GetRequiredService<SqliteTodoStore>();
        var todo = TodoItem.Create("Fenster putzen", null, null, services.GetRequiredService<IClock>().UtcNow).Value;
        await store.SaveAsync(todo);
        var client = await factory.SignedInClientAsync();

        var detail = await client.GetAsync($"/aufgaben/{todo.Id}");
        var plan = await client.GetAsync($"/aufgaben/{todo.Id}/einplanen");
        var missing = await client.GetStringAsync("/aufgaben/gibt-es-nicht");

        detail.StatusCode.Should().Be(HttpStatusCode.OK);
        (await detail.Content.ReadAsStringAsync()).Should().Contain("Fenster putzen").And.Contain("Zeit einplanen");
        plan.StatusCode.Should().Be(HttpStatusCode.OK);
        (await plan.Content.ReadAsStringAsync()).Should().Contain("Zeit einplanen").And.Contain("Andere Zeit");
        missing.Should().Contain("gibt es nicht mehr");
        (await factory.Client().GetAsync($"/aufgaben/{todo.Id}")).StatusCode.Should().Be(HttpStatusCode.Redirect, "nur mit Login");
    }

    private static async Task<CalendarEvent?> EventAsync(SyncCoordinator sync, TodoPlan plan)
        => (await sync.GetEventsAsync(new DateRange(plan.StartUtc.AddDays(-1), plan.EndUtc.AddDays(1))))
            .Select(x => x.Event)
            .FirstOrDefault(e => e.Id == plan.EventId);
}
