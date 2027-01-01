using Microsoft.EntityFrameworkCore;

namespace Judge.Api.Data;

public sealed class JudgeDbContext(DbContextOptions<JudgeDbContext> options) : DbContext(options)
{
    public DbSet<Problem> Problems => Set<Problem>();
    public DbSet<ProblemIo> ProblemIos => Set<ProblemIo>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        // NOCASE: "abc" and "ABC" would be the same folder on Windows.
        model.Entity<Problem>(problem =>
        {
            problem.HasKey(p => p.Code);
            problem.Property(p => p.Code).HasMaxLength(50).UseCollation("NOCASE");
            problem.Property(p => p.Name).HasMaxLength(200);
        });
        model.Entity<ProblemIo>(io =>
        {
            io.HasKey(i => new { i.ProblemCode, i.Number });
            io.Property(i => i.ProblemCode).HasMaxLength(50).UseCollation("NOCASE");
            io.Property(i => i.Number).ValueGeneratedNever();
            io.HasOne<Problem>().WithMany().HasForeignKey(i => i.ProblemCode);
        });
    }
}
