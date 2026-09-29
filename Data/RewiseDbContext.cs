using Microsoft.EntityFrameworkCore;

namespace rewise.Data;

// The single EF Core context for the app. Empty until S-01 adds the first DbSet.
public sealed class RewiseDbContext(DbContextOptions<RewiseDbContext> options) : DbContext(options)
{
}
