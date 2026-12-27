using System.Text.RegularExpressions;
using Fuguruma.Api.Auth;
using Microsoft.EntityFrameworkCore;

namespace Fuguruma.Api.Data;

public sealed partial class AppDb(DbContextOptions<AppDb> options, ICurrentUser me) : DbContext(options)
{
    private readonly ICurrentUser _me = me;
    private Guid Owner => _me.Id;

    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Person> People => Set<Person>();
    public DbSet<AuthorName> AuthorNames => Set<AuthorName>();
    public DbSet<AuthorNameOverride> AuthorNameOverrides => Set<AuthorNameOverride>();
    public DbSet<AuthorNameEffective> AuthorNamesEffective => Set<AuthorNameEffective>();
    public DbSet<PublisherGroup> PublisherGroups => Set<PublisherGroup>();
    public DbSet<Publisher> Publishers => Set<Publisher>();
    public DbSet<PublisherName> PublisherNames => Set<PublisherName>();
    public DbSet<PublisherNameOverride> PublisherNameOverrides => Set<PublisherNameOverride>();
    public DbSet<PublisherNameEffective> PublisherNamesEffective => Set<PublisherNameEffective>();
    public DbSet<Series> Series => Set<Series>();
    public DbSet<SeriesAlias> SeriesAliases => Set<SeriesAlias>();
    public DbSet<WorkTag> WorkTags => Set<WorkTag>();
    public DbSet<WorkAlias> WorkAliases => Set<WorkAlias>();
    public DbSet<AuthorShare> AuthorShares => Set<AuthorShare>();
    public DbSet<PublisherShare> PublisherShares => Set<PublisherShare>();
    public DbSet<BookCover> BookCovers => Set<BookCover>();
    public DbSet<CopyCover> CopyCovers => Set<CopyCover>();
    public DbSet<Work> Works => Set<Work>();
    public DbSet<Book> Books => Set<Book>();
    public DbSet<BookAuthor> BookAuthors => Set<BookAuthor>();
    public DbSet<Copy> Copies => Set<Copy>();
    public DbSet<LookupCache> LookupCaches => Set<LookupCache>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AuthorNameOverride>().HasKey(x => new { x.OwnerId, x.AuthorNameId });
        b.Entity<PublisherNameOverride>().HasKey(x => new { x.OwnerId, x.PublisherNameId });
        b.Entity<BookAuthor>().HasKey(x => new { x.BookId, x.AuthorNameId, x.Role });
        b.Entity<SeriesAlias>().HasKey(x => new { x.OwnerId, x.Name });
        b.Entity<WorkTag>().HasKey(x => new { x.WorkId, x.Name });
        b.Entity<WorkAlias>().HasKey(x => new { x.WorkId, x.Name });
        b.Entity<AuthorShare>().HasKey(x => new { x.OwnerId, x.AuthorNameId });
        b.Entity<PublisherShare>().HasKey(x => new { x.OwnerId, x.PublisherNameId });
        b.Entity<BookCover>().HasKey(x => x.BookId);
        b.Entity<CopyCover>().HasKey(x => x.CopyId);
        b.Entity<LookupCache>().HasKey(x => x.Isbn);
        b.Entity<LookupCache>().Property(x => x.Isbn).ValueGeneratedNever();
        b.Entity<LookupCache>().Property(x => x.Payload).HasColumnType("jsonb");

        // 第一道防線：EF 只查自己的資料。第二道是資料庫的 RLS。
        b.Entity<Series>().HasQueryFilter(x => x.OwnerId == Owner);
        b.Entity<SeriesAlias>().HasQueryFilter(x => x.OwnerId == Owner);
        b.Entity<WorkTag>().HasQueryFilter(x => x.OwnerId == Owner);
        b.Entity<WorkAlias>().HasQueryFilter(x => x.OwnerId == Owner);
        b.Entity<AuthorShare>().HasQueryFilter(x => x.OwnerId == Owner);
        b.Entity<PublisherShare>().HasQueryFilter(x => x.OwnerId == Owner);
        b.Entity<BookCover>().HasQueryFilter(x => x.OwnerId == Owner);
        b.Entity<CopyCover>().HasQueryFilter(x => x.OwnerId == Owner);
        b.Entity<Work>().HasQueryFilter(x => x.OwnerId == Owner);
        b.Entity<Book>().HasQueryFilter(x => x.OwnerId == Owner);
        b.Entity<BookAuthor>().HasQueryFilter(x => x.OwnerId == Owner);
        b.Entity<Copy>().HasQueryFilter(x => x.OwnerId == Owner);
        b.Entity<AuthorNameOverride>().HasQueryFilter(x => x.OwnerId == Owner);
        b.Entity<PublisherNameOverride>().HasQueryFilter(x => x.OwnerId == Owner);

        b.Entity<AuthorNameEffective>().HasNoKey().ToView("author_name_effective");
        b.Entity<PublisherNameEffective>().HasNoKey().ToView("publisher_name_effective");

        foreach (var e in b.Model.GetEntityTypes())
        {
            if (e.GetViewName() is null) e.SetTableName(TableName(e.ClrType));
            foreach (var p in e.GetProperties()) p.SetColumnName(Snake(p.Name));
        }
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        foreach (var e in ChangeTracker.Entries<IOwned>())
            if (e.State == EntityState.Added) e.Entity.OwnerId = Owner;
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }

    public static string TableName(Type t) => Snake(t.Name);
    public static string Snake(string s) => WordStart().Replace(s, "_$0").ToLowerInvariant();

    [GeneratedRegex("(?<!^)[A-Z]")]
    private static partial Regex WordStart();
}
