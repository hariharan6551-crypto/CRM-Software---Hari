using System.Text.Json;
using CrmApp.Models;

namespace CrmApp.Services;

public sealed class ContactStore(IWebHostEnvironment environment)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _filePath = Path.Combine(environment.ContentRootPath, "App_Data", "contacts.json");
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IReadOnlyList<Contact>> GetAllAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await EnsureInitializedAsync();
            return (await ReadAsync()).OrderByDescending(contact => contact.CreatedAt).ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Contact?> GetAsync(Guid id)
    {
        await _gate.WaitAsync();
        try
        {
            await EnsureInitializedAsync();
            return (await ReadAsync()).FirstOrDefault(contact => contact.Id == id);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task AddAsync(Contact contact)
    {
        await _gate.WaitAsync();
        try
        {
            await EnsureInitializedAsync();
            var contacts = await ReadAsync();
            contact.Id = Guid.NewGuid();
            contact.CreatedAt = DateTimeOffset.UtcNow;
            contacts.Add(contact);
            await WriteAsync(contacts);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> UpdateAsync(Contact contact)
    {
        await _gate.WaitAsync();
        try
        {
            await EnsureInitializedAsync();
            var contacts = await ReadAsync();
            var index = contacts.FindIndex(existing => existing.Id == contact.Id);
            if (index < 0)
            {
                return false;
            }

            contact.CreatedAt = contacts[index].CreatedAt;
            contacts[index] = contact;
            await WriteAsync(contacts);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> DeleteAsync(Guid id)
    {
        await _gate.WaitAsync();
        try
        {
            await EnsureInitializedAsync();
            var contacts = await ReadAsync();
            if (!contacts.RemoveAll(contact => contact.Id == id).Equals(1))
            {
                return false;
            }

            await WriteAsync(contacts);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task EnsureInitializedAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        if (File.Exists(_filePath))
        {
            return;
        }

        var sampleContacts = new List<Contact>
        {
            new() { Name = "Alex Morgan", Email = "alex.morgan@example.com", Company = "Northstar Labs", Phone = "555-0101" },
            new() { Name = "Jamie Chen", Email = "jamie.chen@example.com", Company = "Brightpath Studio", Phone = "555-0102" },
            new() { Name = "Taylor Rivera", Email = "taylor.rivera@example.com", Company = "Greenfield Works", Phone = "555-0103" }
        };
        await WriteAsync(sampleContacts);
    }

    private async Task<List<Contact>> ReadAsync()
    {
        await using var stream = File.OpenRead(_filePath);
        return await JsonSerializer.DeserializeAsync<List<Contact>>(stream, JsonOptions) ?? [];
    }

    private async Task WriteAsync(List<Contact> contacts)
    {
        await using var stream = File.Create(_filePath);
        await JsonSerializer.SerializeAsync(stream, contacts, JsonOptions);
    }
}
