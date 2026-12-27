using Npgsql;

namespace CrmApp.Services;

public sealed record NexoChatMessage(string Role, string Content);

public sealed class NexoConversationStore(NpgsqlDataSource dataSource)
{
    public async Task<Guid> GetOrCreateAsync(Guid? conversationId, Guid userId, string initialTitle, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        if (conversationId is Guid existingId)
        {
            await using var verify = new NpgsqlCommand(
                "SELECT 1 FROM clubcrm.ai_conversations WHERE id=@id AND user_id=@user_id;", connection);
            verify.Parameters.AddWithValue("id", existingId);
            verify.Parameters.AddWithValue("user_id", userId);
            if (await verify.ExecuteScalarAsync(cancellationToken) is null)
                throw new UnauthorizedAccessException("This conversation is not available to your account.");
            return existingId;
        }

        var id = Guid.NewGuid();
        await using var insert = new NpgsqlCommand("""
            INSERT INTO clubcrm.ai_conversations(id,user_id,title)
            VALUES(@id,@user_id,@title);
            """, connection);
        insert.Parameters.AddWithValue("id", id);
        insert.Parameters.AddWithValue("user_id", userId);
        insert.Parameters.AddWithValue("title", string.IsNullOrWhiteSpace(initialTitle)
            ? "New conversation" : initialTitle.Trim()[..Math.Min(120, initialTitle.Trim().Length)]);
        await insert.ExecuteNonQueryAsync(cancellationToken);
        return id;
    }

    public async Task<IReadOnlyList<NexoChatMessage>> GetHistoryAsync(Guid conversationId, Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT m.role,m.content
            FROM clubcrm.ai_messages m
            JOIN clubcrm.ai_conversations c ON c.id=m.conversation_id
            WHERE c.id=@conversation_id AND c.user_id=@user_id
              AND m.role IN ('user','assistant')
            ORDER BY m.created_at DESC,m.id DESC
            LIMIT 12;
            """, connection);
        command.Parameters.AddWithValue("conversation_id", conversationId);
        command.Parameters.AddWithValue("user_id", userId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var messages = new List<NexoChatMessage>();
        while (await reader.ReadAsync(cancellationToken))
            messages.Add(new NexoChatMessage(reader.GetString(0), reader.GetString(1)));
        messages.Reverse();
        return messages;
    }

    public async Task AddMessageAsync(Guid conversationId, Guid userId, string role, string content, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var insert = new NpgsqlCommand("""
            INSERT INTO clubcrm.ai_messages(conversation_id,role,content)
            SELECT id,@role,@content FROM clubcrm.ai_conversations
            WHERE id=@conversation_id AND user_id=@user_id;
            """, connection, transaction);
        insert.Parameters.AddWithValue("conversation_id", conversationId);
        insert.Parameters.AddWithValue("user_id", userId);
        insert.Parameters.AddWithValue("role", role);
        insert.Parameters.AddWithValue("content", content);
        if (await insert.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new UnauthorizedAccessException("This conversation is not available to your account.");

        await using var update = new NpgsqlCommand("""
            UPDATE clubcrm.ai_conversations SET updated_at=now()
            WHERE id=@conversation_id AND user_id=@user_id;
            """, connection, transaction);
        update.Parameters.AddWithValue("conversation_id", conversationId);
        update.Parameters.AddWithValue("user_id", userId);
        await update.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
