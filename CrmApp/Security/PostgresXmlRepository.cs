using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Npgsql;

namespace CrmApp.Security;

/// <summary>
/// Stores ASP.NET Core Data Protection key-ring XML in Neon PostgreSQL so
/// authentication and antiforgery tokens remain decryptable across Vercel instances.
/// Access to this table must remain restricted to the application database role.
/// </summary>
public sealed class PostgresXmlRepository(NpgsqlDataSource dataSource) : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        var elements = new List<XElement>();
        using var connection = dataSource.OpenConnection();
        using var command = new NpgsqlCommand(
            "SELECT key_xml FROM clubcrm.data_protection_keys ORDER BY created_at, friendly_name",
            connection);
        using var reader = command.ExecuteReader();
        while (reader.Read())
            elements.Add(XElement.Parse(reader.GetString(0)));
        return elements;
    }

    public void StoreElement(XElement element, string? friendlyName)
    {
        using var connection = dataSource.OpenConnection();
        using var command = new NpgsqlCommand("""
            INSERT INTO clubcrm.data_protection_keys (friendly_name, key_xml)
            VALUES (@friendly_name, @key_xml)
            ON CONFLICT (friendly_name) DO NOTHING
            """, connection);
        command.Parameters.AddWithValue("friendly_name", friendlyName ?? Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("key_xml", element.ToString(SaveOptions.DisableFormatting));
        command.ExecuteNonQuery();
    }
}
