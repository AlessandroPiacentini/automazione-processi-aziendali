using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace GECO.Corso.Infrastructure.Persistence;

/// <summary>Usata solo da `dotnet ef migrations`: non serve avviare l'app.</summary>
public class CorsoDesignTimeFactory : IDesignTimeDbContextFactory<CorsoDbContext>
{
    public CorsoDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<CorsoDbContext>()
            .UseSqlite("Data Source=design-time.db")
            .Options;
        return new CorsoDbContext(options);
    }
}
