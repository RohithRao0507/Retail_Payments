using Microsoft.EntityFrameworkCore;
using TransactionsIngest.App.Data;

namespace TransactionsIngest.Tests.Helpers;


//Creates an isolated, file-backed SQLite database for each test.
// Using a real file (rather than :memory:) avoids shared-connection quirks
// that can cause false failures when EF opens multiple connections to the same
// in-process SQLite instance.

public static class DbFactory
{
    public static AppDbContext Create(out string dbPath)
    {
        dbPath = Path.Combine(Path.GetTempPath(), $"test_{Guid.NewGuid():N}.db");
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={dbPath}")
            .Options;
        var db = new AppDbContext(opts);
        db.Database.EnsureCreated();
        return db;
    }


    public static AppDbContext Create() => Create(out _);
}
