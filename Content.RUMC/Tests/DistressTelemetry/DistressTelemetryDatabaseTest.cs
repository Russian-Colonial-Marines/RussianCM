using Content.Server.Database;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Content.IntegrationTests._RuMC14.DistressTelemetry;

// CMU14: exercise migrations, parameterized writes and foreign keys against the actual game schema.
[TestFixture]
public sealed class DistressTelemetryDatabaseTest
{
    [Test]
    public async Task LatestSnapshotSurvivesOutOfOrderWritesSqlite()
    {
        await using var db = new SqliteServerDbContext(new DbContextOptionsBuilder<SqliteServerDbContext>()
            .UseSqlite("Data Source=:memory:;Foreign Keys=True").Options);
        await db.Database.OpenConnectionAsync();
        await CheckLatestSnapshot(db);
    }

    [Test]
    public async Task LatestSnapshotSurvivesOutOfOrderWritesPostgres()
    {
        var connection = Environment.GetEnvironmentVariable("CMU_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connection))
            Assert.Ignore("Set CMU_TEST_POSTGRES to a disposable local cmu_integration database.");

        var builder = new NpgsqlConnectionStringBuilder(connection);
        Assert.That(builder.Host, Is.EqualTo("127.0.0.1"));
        Assert.That(builder.Database, Is.EqualTo("cmu_integration"));
        await using var db = new PostgresServerDbContext(new DbContextOptionsBuilder<PostgresServerDbContext>()
            .UseNpgsql(builder.ConnectionString).Options);
        await CheckLatestSnapshot(db);
    }

    private static async Task CheckLatestSnapshot(ServerDbContext db)
    {
        await db.Database.MigrateAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var round = new Round { Server = new() { Name = $"Distress-{Guid.NewGuid():N}" }, StartDate = DateTime.UtcNow };
        db.Round.Add(round);
        await db.SaveChangesAsync();

        const string final = """{"map":"Hope's Retreat","winner":"Xeno"}""";
        var snapshots = db.Set<RuMCDistressTelemetry>().AsNoTracking().Where(row => row.RoundId == round.Id);
        await ServerDbBase.UpsertDistressTelemetry(db, round.Id, 1, "{}");
        await ServerDbBase.UpsertDistressTelemetry(db, round.Id, 3, final);
        var latest = await snapshots.SingleAsync();
        await ServerDbBase.UpsertDistressTelemetry(db, round.Id, 2, "{}");
        await ServerDbBase.UpsertDistressTelemetry(db, round.Id, 3, "{}");
        var saved = await snapshots.SingleAsync();
        Assert.Multiple(() =>
        {
            Assert.That(saved.Sequence, Is.EqualTo(3));
            Assert.That(saved.Payload, Is.EqualTo(final));
            Assert.That(saved.RecordedAt, Is.Not.EqualTo(default(DateTime)));
            Assert.That(saved.RecordedAt, Is.EqualTo(latest.RecordedAt));
        });

        await db.Round.Where(row => row.Id == round.Id).ExecuteDeleteAsync();
        Assert.That(await snapshots.AnyAsync(), Is.False);
    }
}
