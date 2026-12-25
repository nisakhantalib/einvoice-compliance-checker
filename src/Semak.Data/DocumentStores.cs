using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;
using Semak.Core;

namespace Semak.Data;

public class DocumentStoreOptions
{
    /// <summary>"Mongo" or "File".</summary>
    public string Provider { get; set; } = "File";
    public string MongoConnectionString { get; set; } = "mongodb://localhost:27017";
    public string MongoDatabase { get; set; } = "semak";
    public string FilePath { get; set; } = "App_Data/documents";
}

// ---------------------------------------------------------------- MongoDB

public class RawFileDocument
{
    [BsonId]
    public string Id { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Content { get; set; } = "";
    public long SizeBytes { get; set; }
    public DateTime UploadedAtUtc { get; set; }
    public string UploadedBy { get; set; } = "";
}

public class AuditDocument
{
    [BsonId]
    public ObjectId Id { get; set; }
    public DateTime AtUtc { get; set; }
    public string Actor { get; set; } = "";
    public string Action { get; set; } = "";
    public string Subject { get; set; } = "";
    public Dictionary<string, string> Details { get; set; } = new();
}

/// <summary>
/// The uploaded file and the audit trail live in MongoDB: each is a self-contained document
/// whose shape can change without a schema migration, and neither is joined to other tables.
/// </summary>
public class MongoDocumentStore : IDocumentStore
{
    private readonly IMongoDatabase _database;
    private readonly IMongoCollection<RawFileDocument> _files;
    private readonly IMongoCollection<AuditDocument> _audit;

    public MongoDocumentStore(IOptions<DocumentStoreOptions> options)
    {
        var settings = MongoClientSettings.FromConnectionString(options.Value.MongoConnectionString);
        settings.ServerSelectionTimeout = TimeSpan.FromSeconds(5);
        var client = new MongoClient(settings);
        _database = client.GetDatabase(options.Value.MongoDatabase);
        _files = _database.GetCollection<RawFileDocument>("raw_files");
        _audit = _database.GetCollection<AuditDocument>("audit_log");
    }

    public string Name => "MongoDB";

    public async Task<string> SaveFileAsync(string fileName, string content, string uploadedBy, DateTime uploadedAtUtc,
        CancellationToken cancellationToken = default)
    {
        var document = new RawFileDocument
        {
            Id = Guid.NewGuid().ToString("N"),
            FileName = fileName,
            Content = content,
            SizeBytes = Encoding.UTF8.GetByteCount(content),
            UploadedAtUtc = uploadedAtUtc,
            UploadedBy = uploadedBy
        };
        await _files.InsertOneAsync(document, cancellationToken: cancellationToken);
        return document.Id;
    }

    public async Task<StoredFile?> GetFileAsync(string id, CancellationToken cancellationToken = default)
    {
        var document = await _files.Find(f => f.Id == id).FirstOrDefaultAsync(cancellationToken);
        return document is null
            ? null
            : new StoredFile(document.Id, document.FileName, document.Content, document.UploadedAtUtc, document.UploadedBy);
    }

    public Task AppendAuditAsync(AuditEntry entry, CancellationToken cancellationToken = default)
    {
        var document = new AuditDocument
        {
            Id = ObjectId.GenerateNewId(),
            AtUtc = entry.AtUtc,
            Actor = entry.Actor,
            Action = entry.Action,
            Subject = entry.Subject,
            Details = new Dictionary<string, string>(entry.Details)
        };
        return _audit.InsertOneAsync(document, cancellationToken: cancellationToken);
    }

    public async Task<bool> PingAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _database.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1), cancellationToken: cancellationToken);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

// ---------------------------------------------------------------- Files on disk (quick start and tests)

public class FileDocumentStore : IDocumentStore
{
    private static readonly SemaphoreSlim AuditLock = new(1, 1);
    private readonly string _root;

    public FileDocumentStore(IOptions<DocumentStoreOptions> options)
    {
        _root = Path.GetFullPath(options.Value.FilePath);
        Directory.CreateDirectory(Path.Combine(_root, "raw_files"));
    }

    public string Name => "Files on disk";

    public async Task<string> SaveFileAsync(string fileName, string content, string uploadedBy, DateTime uploadedAtUtc,
        CancellationToken cancellationToken = default)
    {
        var id = Guid.NewGuid().ToString("N");
        var record = new StoredFile(id, fileName, content, uploadedAtUtc, uploadedBy);
        await File.WriteAllTextAsync(PathFor(id), JsonSerializer.Serialize(record), Encoding.UTF8, cancellationToken);
        return id;
    }

    public async Task<StoredFile?> GetFileAsync(string id, CancellationToken cancellationToken = default)
    {
        // Ids are 32 hexadecimal characters. Anything else is refused so an id can never walk out of the folder.
        if (id.Length != 32 || !id.All(Uri.IsHexDigit)) return null;
        var path = PathFor(id);
        if (!File.Exists(path)) return null;
        var json = await File.ReadAllTextAsync(path, Encoding.UTF8, cancellationToken);
        return JsonSerializer.Deserialize<StoredFile>(json);
    }

    public async Task AppendAuditAsync(AuditEntry entry, CancellationToken cancellationToken = default)
    {
        var line = JsonSerializer.Serialize(entry) + Environment.NewLine;
        await AuditLock.WaitAsync(cancellationToken);
        try
        {
            await File.AppendAllTextAsync(Path.Combine(_root, "audit_log.jsonl"), line, Encoding.UTF8, cancellationToken);
        }
        finally
        {
            AuditLock.Release();
        }
    }

    public Task<bool> PingAsync(CancellationToken cancellationToken = default) => Task.FromResult(Directory.Exists(_root));

    private string PathFor(string id) => Path.Combine(_root, "raw_files", id + ".json");
}
