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

    [Fact]
    public async Task Stores_the_repeat_and_saves_a_completion_together()
    {
        await using var temp = new TempDatabase();
        await using var db = temp.Open();
        var store = new SqliteTodoStore(db);
        var series = TodoItem.Create("Müll", new DateOnly(2027, 1, 31), new TimeOnly(7, 0), Now, TodoRepeat.Monthly).Value;
        await store.SaveAsync(series);
        (await store.FindAsync(series.Id)).Should().Be(series);

        var completion = series.Complete(new DateTimeOffset(2027, 1, 31, 8, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc);
        await store.SaveAsync(completion);

        (await store.GetAllAsync()).Should().BeEquivalentTo([completion.Done, completion.Next!]);
        (await store.FindAsync(series.Id))!.DueDate.Should().Be(new DateOnly(2027, 2, 28));
        (await store.FindAsync(series.Id))!.RepeatAnchor.Should().Be(new DateOnly(2027, 1, 31));
    }

    [Fact]
    public async Task Tasks_from_before_the_repeat_migration_load_as_one_off()
    {
        await using var temp = new TempDatabase();
        using (var old = new SQLite.SQLiteConnection(temp.Path))
        {
            old.Execute("CREATE TABLE SchemaVersion (Version INTEGER NOT NULL)");
            foreach (var sql in DatabaseSchema.Migrations.Take(4).SelectMany(m => m))
            {
                old.Execute(sql);
            }

            old.Execute("INSERT INTO SchemaVersion (Version) VALUES (4)");
            old.Execute("INSERT INTO Todo (Id, Title, DueDate, DueTime, CreatedUtcTicks, DoneUtcTicks, ReminderSent) VALUES ('alt', 'Alt', '2026-12-09', NULL, ?, NULL, 0)", Now.UtcTicks);
        }

        await using var db = temp.Open();
        var loaded = await new SqliteTodoStore(db).FindAsync("alt");

        loaded.Should().Be(new TodoItem("alt", "Alt", new DateOnly(2026, 12, 9), null, Now));
        loaded!.Repeat.Should().Be(TodoRepeat.None);
    }

    [Fact]
    public async Task Stores_list_priority_notes_and_the_calendar_block()
    {
        await using var temp = new TempDatabase();
        await using var db = temp.Open();
        var store = new SqliteTodoStore(db);
        var todo = TodoItem.Create("Steuer", new DateOnly(2026, 12, 9), null, Now).Value
            .WithDetails("Finanzen", TodoPriority.High, "Belege im Ordner").Value
            .PlannedAs(new TodoPlan("cal-1", "event-1", Now.AddDays(1), 45), TimeZoneInfo.Utc);

        await store.SaveAsync(todo);
        (await store.FindAsync(todo.Id)).Should().Be(todo);

        var plain = TodoItem.Create("Keller", null, null, Now).Value;
        await store.SaveAsync(plain);
        var loaded = await store.FindAsync(plain.Id);
        loaded!.Priority.Should().Be(TodoPriority.Normal);
        loaded.Plan.Should().BeNull();
        loaded.ListName.Should().BeNull();
    }
}
