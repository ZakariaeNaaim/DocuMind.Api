using DocuMind.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace DocuMind.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<DocumentChunk> DocumentChunks => Set<DocumentChunk>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DocumentChunk>(entity =>
        {
            entity.ToTable("DocumentChunks", table =>
                table.HasCheckConstraint("CK_DocumentChunks_ChunkIndex", "[ChunkIndex] >= 0"));
            entity.HasKey(chunk => chunk.Id);
            entity.Property(chunk => chunk.SourceTitle).HasMaxLength(300).IsRequired();
            entity.Property(chunk => chunk.Content).IsRequired();
            entity.Property(chunk => chunk.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(chunk => chunk.Embedding).HasColumnType("vector(768)").IsRequired();
            entity.HasIndex(chunk => new { chunk.SourceTitle, chunk.ChunkIndex });
            entity.HasIndex(chunk => chunk.CreatedAt);
        });
    }
}
