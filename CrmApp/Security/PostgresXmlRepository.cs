using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Npgsql;

namespace CrmApp.Security;

/// <summary>
/// Stores ASP.NET Core Data Protection key-ring XML in Neon PostgreSQL.
/// The XML is encrypted at rest with an application secret shared by all instances.
/// </summary>
public sealed class PostgresXmlRepository : IXmlRepository
{
    private const string EncryptedPrefix = "enc:v1:";
    private readonly NpgsqlDataSource _dataSource;
    private readonly byte[] _encryptionKey;
    private readonly string _tableName;

    public PostgresXmlRepository(NpgsqlDataSource dataSource, string? encryptionKey, string? tableName)
    {
        _dataSource = dataSource;
        _tableName = string.IsNullOrWhiteSpace(tableName) ? "clubcrm.data_protection_keys" : tableName.Trim();
        if (_tableName is not ("clubcrm.data_protection_keys" or "clubcrm.data_protection_keys_preview"))
            throw new InvalidOperationException("CLUBNEX_DATA_PROTECTION_TABLE must be a supported key-ring table.");
        if (string.IsNullOrWhiteSpace(encryptionKey))
            throw new InvalidOperationException("CLUBNEX_DATA_PROTECTION_KEY must be configured.");

        try
        {
            _encryptionKey = Convert.FromBase64String(encryptionKey);
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException("CLUBNEX_DATA_PROTECTION_KEY must be a Base64-encoded 256-bit key.", ex);
        }

        if (_encryptionKey.Length != 32)
            throw new InvalidOperationException("CLUBNEX_DATA_PROTECTION_KEY must decode to exactly 32 bytes.");
    }

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        var rows = new List<(string FriendlyName, string XmlData)>();
        using (var connection = _dataSource.OpenConnection())
        using (var command = new NpgsqlCommand(
            $"SELECT friendly_name, xml_data FROM {_tableName} ORDER BY updated_at, friendly_name",
            connection))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
                rows.Add((reader.GetString(0), reader.GetString(1)));
        }

        var elements = new List<XElement>(rows.Count);
        foreach (var row in rows)
        {
            var xml = row.XmlData.StartsWith(EncryptedPrefix, StringComparison.Ordinal)
                ? Decrypt(row.XmlData[EncryptedPrefix.Length..])
                : row.XmlData;

            var element = XElement.Parse(xml);
            elements.Add(element);

            // Upgrade any legacy plaintext key records on first successful read.
            if (!row.XmlData.StartsWith(EncryptedPrefix, StringComparison.Ordinal))
                StoreEncrypted(row.FriendlyName, xml);
        }

        return elements;
    }

    public void StoreElement(XElement element, string? friendlyName)
    {
        var name = friendlyName ?? Guid.NewGuid().ToString("N");
        StoreEncrypted(name, element.ToString(SaveOptions.DisableFormatting));
    }

    private void StoreEncrypted(string friendlyName, string xml)
    {
        var encrypted = EncryptedPrefix + Encrypt(xml);
        using var connection = _dataSource.OpenConnection();
        using var command = new NpgsqlCommand($"""
            INSERT INTO {_tableName} (friendly_name, xml_data, updated_at)
            VALUES (@friendly_name, @xml_data, now())
            ON CONFLICT (friendly_name) DO UPDATE
            SET xml_data = EXCLUDED.xml_data, updated_at = now()
            """, connection);
        command.Parameters.AddWithValue("friendly_name", friendlyName);
        command.Parameters.AddWithValue("xml_data", encrypted);
        command.ExecuteNonQuery();
    }

    private string Encrypt(string plaintext)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        var ciphertext = new byte[plaintextBytes.Length];
        var tag = new byte[16];

        using var aes = new AesGcm(_encryptionKey, tag.Length);
        aes.Encrypt(nonce, plaintextBytes, ciphertext, tag);

        var payload = new byte[nonce.Length + tag.Length + ciphertext.Length];
        Buffer.BlockCopy(nonce, 0, payload, 0, nonce.Length);
        Buffer.BlockCopy(tag, 0, payload, nonce.Length, tag.Length);
        Buffer.BlockCopy(ciphertext, 0, payload, nonce.Length + tag.Length, ciphertext.Length);
        return Convert.ToBase64String(payload);
    }

    private string Decrypt(string encodedPayload)
    {
        var payload = Convert.FromBase64String(encodedPayload);
        if (payload.Length < 28)
            throw new CryptographicException("Stored Data Protection key record is invalid.");

        var nonce = payload.AsSpan(0, 12);
        var tag = payload.AsSpan(12, 16);
        var ciphertext = payload.AsSpan(28);
        var plaintext = new byte[ciphertext.Length];

        using var aes = new AesGcm(_encryptionKey, 16);
        aes.Decrypt(nonce, ciphertext, tag, plaintext);
        return Encoding.UTF8.GetString(plaintext);
    }
}
