using LifeDashboard.Core.Todos;
using LifeDashboard.Infrastructure.Persistence;

namespace LifeDashboard.Infrastructure.Tests;

public sealed class TodoStoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Saves_completes_reminds_and_cleans_up()
    {
        await using var temp = new TempDatabase();
        await using var db = temp.Open();
        var store = new SqliteTodoStore(db);
        var todo = TodoItem.Create("Zahnarzt", new DateOnly(2026, 12, 9), new TimeOnly(10, 30), Now).Value;
        var someday = TodoItem.Create("Keller", null, null, Now).Value;

        await store.SaveAsync(todo);
        await store.SaveAsync(someday);
        (await store.FindAsync(todo.Id)).Should().Be(todo);
        (await store.GetAllAsync()).Should().HaveCount(2);

        await store.MarkRemindedAsync(todo.Id);
        (await store.SetDoneAsync(todo.Id, true, Now)).Should().BeTrue();
        (await store.FindAsync(todo.Id)).Should().Be(todo with { ReminderSent = true, DoneUtc = Now });
        (await store.SetDoneAsync("fehlt", true, Now)).Should().BeFalse();

        (await store.CleanUpAsync(Now.AddDays(29))).Should().Be(0);
        (await store.CleanUpAsync(Now.AddDays(31))).Should().Be(1, "erledigt vor über 30 Tagen");
        (await store.GetAllAsync()).Should().Equal(someday);

        (await store.DeleteAsync(someday.Id)).Should().BeTrue();
        (await store.GetAllAsync()).Should().BeEmpty();
    }
}
