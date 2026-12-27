namespace Fuguruma.Api.Data;

// 屬性名稱會自動轉成 snake_case 欄位名（見 AppDb）。資料表由 db/*.sql 建立，不使用 EF migration。

public interface IOwned { Guid OwnerId { get; set; } }

public sealed class AppUser
{
    public Guid Id { get; set; }
    public required string Email { get; set; }
    public string? GoogleSub { get; set; }
    public string DisplayName { get; set; } = "";
    public bool IsAdmin { get; set; }
    /// <summary>沒有個別設定的書要不要開放給群組。</summary>
    public bool ShareDefault { get; set; }
}

public sealed class Person { public Guid Id { get; set; } = Guid.CreateVersion7(); public required string Name { get; set; } }

/// <summary>書上印的作者署名。多個署名可指向同一個 Person。</summary>
public sealed class AuthorName
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public Guid? PersonId { get; set; }
}

public sealed class PublisherGroup { public Guid Id { get; set; } = Guid.CreateVersion7(); public required string Name { get; set; } }

public sealed class Publisher
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public Guid? GroupId { get; set; }
}

/// <summary>書上印的出版社名稱。多個名稱可指向同一家 Publisher。</summary>
public sealed class PublisherName
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public Guid? PublisherId { get; set; }
}

public sealed class AuthorNameOverride : IOwned
{
    public Guid OwnerId { get; set; }
    public Guid AuthorNameId { get; set; }
    public Guid PersonId { get; set; }
}

public sealed class PublisherNameOverride : IOwned
{
    public Guid OwnerId { get; set; }
    public Guid PublisherNameId { get; set; }
    public Guid PublisherId { get; set; }
}

/// <summary>套用個人覆寫後的對應（唯讀 view）。</summary>
public sealed class AuthorNameEffective { public Guid Id { get; set; } public string Name { get; set; } = ""; public Guid? PersonId { get; set; } public bool IsOverride { get; set; } }
public sealed class PublisherNameEffective { public Guid Id { get; set; } public string Name { get; set; } = ""; public Guid? PublisherId { get; set; } public bool IsOverride { get; set; } }

public sealed class Series : IOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OwnerId { get; set; }
    public required string Name { get; set; }
    /// <summary>上層系列，可以有很多層。</summary>
    public Guid? ParentId { get; set; }
    /// <summary>主系列只用來分組，不直接放書。可以和一個系列同名，彼此沒有關聯。</summary>
    public bool IsMain { get; set; }
    /// <summary>開放給群組。null 是沒設定，看上層系列。</summary>
    public bool? Shared { get; set; }
}

/// <summary>合併掉的系列名稱，之後匯入或新增時會歸到合併後的系列。</summary>
public sealed class SeriesAlias : IOwned
{
    public Guid OwnerId { get; set; }
    public required string Name { get; set; }
    public Guid SeriesId { get; set; }
}

/// <summary>使用者自訂的標籤。跟著作品走，沒有書使用就不存在。</summary>
public sealed class WorkTag : IOwned
{
    public Guid OwnerId { get; set; }
    public Guid WorkId { get; set; }
    public required string Name { get; set; }
}

/// <summary>書名的別名。和標籤一樣跟著作品走。</summary>
public sealed class WorkAlias : IOwned
{
    public Guid OwnerId { get; set; }
    public Guid WorkId { get; set; }
    public required string Name { get; set; }
}

/// <summary>這位作者的書要不要開放給群組。設在一個署名上，同一人的其他署名也算。</summary>
public sealed class AuthorShare : IOwned
{
    public Guid OwnerId { get; set; }
    public Guid AuthorNameId { get; set; }
    public bool Shared { get; set; }
}

/// <summary>這家出版社的書要不要開放給群組。設在一個名稱上，同一家的其他名稱也算。</summary>
public sealed class PublisherShare : IOwned
{
    public Guid OwnerId { get; set; }
    public Guid PublisherNameId { get; set; }
    public bool Shared { get; set; }
}

/// <summary>自己上傳的封面。SourceUrl 是上傳前的封面網址，移除時換回去。</summary>
public sealed class BookCover : IOwned
{
    public Guid OwnerId { get; set; }
    public Guid BookId { get; set; }
    public required string Type { get; set; }
    public required byte[] Image { get; set; }
    public string? SourceUrl { get; set; }
}

/// <summary>某一本自己的封面，和同一個 ISBN 的其他本外觀不同時才有。</summary>
public sealed class CopyCover : IOwned
{
    public Guid OwnerId { get; set; }
    public Guid CopyId { get; set; }
    public required string Type { get; set; }
    public required byte[] Image { get; set; }
}

/// <summary>同一本書的不同版本共用一個 Work，閱讀狀態記在這裡。</summary>
public sealed class Work : IOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OwnerId { get; set; }
    public string Status { get; set; } = "unread";
    public DateOnly? FinishedOn { get; set; }
    /// <summary>開放給群組。null 是沒設定，看系列、作者和使用者預設，算法在 008 的 work_sharing。</summary>
    public bool? Shared { get; set; }
}

public sealed class Book : IOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OwnerId { get; set; }
    public Guid WorkId { get; set; }
    public long? Isbn { get; set; }
    public required string Title { get; set; }
    public Guid? PublisherNameId { get; set; }
    public Guid? SeriesId { get; set; }
    public decimal? SeriesNo { get; set; }
    public string PubDate { get; set; } = "";
    public string? CoverUrl { get; set; }
    /// <summary>清單和封面牆用這張封面。都沒有指定時的順序在 011 的 work_cover。</summary>
    public bool MainCover { get; set; }
    public string Note { get; set; } = "";
}

public sealed class BookAuthor : IOwned
{
    public Guid OwnerId { get; set; }
    public Guid BookId { get; set; }
    public Guid AuthorNameId { get; set; }
    public string Role { get; set; } = "著";
    public int Position { get; set; }
}

public sealed class Copy : IOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OwnerId { get; set; }
    public Guid BookId { get; set; }
    public required string Kind { get; set; }
    public string Platform { get; set; } = "";
    /// <summary>這一本自己的說明，例如錯印版。Book.Note 是同一個 ISBN 共用的。</summary>
    public string Note { get; set; } = "";
    public string Location { get; set; } = "";
    /// <summary>這一本自己的封面。null 是和同一個 ISBN 的共用 Book.CoverUrl。</summary>
    public string? CoverUrl { get; set; }
    public bool MainCover { get; set; }
    public string? Source { get; set; }
    public string? ExternalId { get; set; }
}

public sealed class LookupCache
{
    public long Isbn { get; set; }
    public required string Payload { get; set; }
    public DateTimeOffset FetchedAt { get; set; } = DateTimeOffset.UtcNow;
}
