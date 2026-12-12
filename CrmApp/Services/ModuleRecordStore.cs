using System.Text.Json;
using CrmApp.Models;

namespace CrmApp.Services;

public sealed class ModuleRecordStore(IWebHostEnvironment environment)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _filePath = Path.Combine(environment.ContentRootPath, "App_Data", "module-records.json");
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IReadOnlyList<ModuleRecord>> GetAllAsync(string moduleSlug)
    {
        await _gate.WaitAsync();
        try
        {
            var data = await LoadAsync();
            return data[moduleSlug].OrderByDescending(record => record.CreatedAt).ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ModuleRecord?> GetAsync(string moduleSlug, Guid id)
    {
        await _gate.WaitAsync();
        try
        {
            var data = await LoadAsync();
            return data[moduleSlug].FirstOrDefault(record => record.Id == id);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task AddAsync(string moduleSlug, ModuleRecord record)
    {
        await _gate.WaitAsync();
        try
        {
            var data = await LoadAsync();
            record.Id = Guid.NewGuid();
            record.CreatedAt = DateTimeOffset.UtcNow;
            data[moduleSlug].Add(record);
            await SaveAsync(data);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> UpdateAsync(string moduleSlug, ModuleRecord record)
    {
        await _gate.WaitAsync();
        try
        {
            var data = await LoadAsync();
            var records = data[moduleSlug];
            var index = records.FindIndex(existing => existing.Id == record.Id);
            if (index < 0)
            {
                return false;
            }

            record.CreatedAt = records[index].CreatedAt;
            records[index] = record;
            await SaveAsync(data);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> DeleteAsync(string moduleSlug, Guid id)
    {
        await _gate.WaitAsync();
        try
        {
            var data = await LoadAsync();
            if (data[moduleSlug].RemoveAll(record => record.Id == id) != 1)
            {
                return false;
            }

            await SaveAsync(data);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Dictionary<string, List<ModuleRecord>>> LoadAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        if (!File.Exists(_filePath))
        {
            var seeded = ClubModuleCatalog.All.ToDictionary(
                module => module.Slug,
                module => module.SampleRecords.Select(CloneSeed).ToList());
            await SaveAsync(seeded);
            return seeded;
        }

        await using var stream = File.OpenRead(_filePath);
        var saved = await JsonSerializer.DeserializeAsync<Dictionary<string, List<ModuleRecord>>>(stream, JsonOptions) ?? [];
        foreach (var module in ClubModuleCatalog.All)
        {
            saved.TryAdd(module.Slug, []);
        }

        return saved;
    }

    private async Task SaveAsync(Dictionary<string, List<ModuleRecord>> records)
    {
        await using var stream = File.Create(_filePath);
        await JsonSerializer.SerializeAsync(stream, records, JsonOptions);
    }

    private static ModuleRecord CloneSeed(ModuleRecord record) => new()
    {
        Name = record.Name,
        Description = record.Description,
        Status = record.Status,
        Venue = record.Venue,
        ScheduledAt = record.ScheduledAt,
        Amount = record.Amount,
        CreatedAt = record.CreatedAt
    };
}
