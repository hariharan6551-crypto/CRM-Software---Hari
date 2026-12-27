using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace CrmApp.Services;

public sealed class NexoAiService(
    HttpClient httpClient,
    IConfiguration configuration,
    ILogger<NexoAiService> logger)
{
    public async Task<string?> GenerateReplyAsync(
        IReadOnlyList<NexoChatMessage> history,
        string question,
        string authorizedCrmContext,
        CancellationToken cancellationToken)
    {
        // Prefer a provider-neutral OpenAI-compatible endpoint. Neon AI Gateway remains
        // supported as a legacy fallback, but is never required by CLUBNEX.
        var usesLegacyNeonGateway =
            string.IsNullOrWhiteSpace(configuration["NEXO_AI_BASE_URL"]) &&
            string.IsNullOrWhiteSpace(configuration["OPENAI_BASE_URL"]) &&
            !string.IsNullOrWhiteSpace(configuration["NEON_AI_GATEWAY_BASE_URL"]);
        var baseUrl = new[]
            {
                configuration["NEXO_AI_BASE_URL"],
                configuration["OPENAI_BASE_URL"],
                configuration["NEON_AI_GATEWAY_BASE_URL"]
            }.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))
            ?? "https://api.openai.com/v1";
        var token = new[]
            {
                configuration["NEXO_AI_API_KEY"],
                configuration["OPENAI_API_KEY"],
                configuration["NEON_AI_GATEWAY_TOKEN"]
            }.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        var model = new[]
            {
                configuration["NEXO_AI_MODEL"],
                configuration["OPENAI_MODEL"],
                configuration["NEON_AI_GATEWAY_MODEL"]
            }.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))
            ?? "gpt-4o-mini";
        if (string.IsNullOrWhiteSpace(token))
            return null;

        var messages = new List<object>
        {
            new
            {
                role = "system",
                content = """
                    You are NEXO AI, the business intelligence assistant inside CLUBNEX. The in-product assistant persona is REXO.
                    Answer in clear, concise language. Understand natural phrasing, follow-up questions and conversational references.
                    Use only the authorized CRM context supplied in this request and the conversation history. Never invent member,
                    payment, booking, ticket, venue, or revenue records. If the supplied context does not contain the answer, say so.
                    Respect the current user's role and venue scope; do not infer or reveal restricted data. Do not write SQL or claim
                    that a database change was made. You cannot execute actions. For refunds, membership activation, payment changes,
                    member deletion, access changes, or other consequential operations, explain the relevant workflow and require
                    the user to complete the authorized application action with its confirmation step.
                    """
            }
        };

        foreach (var item in history.TakeLast(12))
            messages.Add(new { role = item.Role, content = item.Content });

        messages.Add(new
        {
            role = "user",
            content = $"Authorized live CRM context (source: PostgreSQL; do not exceed this scope):\n{authorizedCrmContext}\n\nUser question: {question}"
        });

        var chatCompletionsPath = usesLegacyNeonGateway ? "/v1/chat/completions" : "/chat/completions";
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{baseUrl.TrimEnd('/')}{chatCompletionsPath}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            model,
            messages,
            temperature = 0.2,
            max_tokens = 700
        });

        try
        {
            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("NEXO AI Gateway returned HTTP {StatusCode}. Falling back to deterministic CRM summaries.", (int)response.StatusCode);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (!document.RootElement.TryGetProperty("choices", out var choices) ||
                choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0 ||
                !choices[0].TryGetProperty("message", out var message) ||
                !message.TryGetProperty("content", out var content))
            {
                logger.LogWarning("NEXO AI Gateway response did not contain choices[0].message.content.");
                return null;
            }

            if (content.ValueKind == JsonValueKind.String)
            {
                var reply = content.GetString()?.Trim();
                return string.IsNullOrWhiteSpace(reply) ? null : reply;
            }

            if (content.ValueKind == JsonValueKind.Array)
            {
                var text = string.Join("\n", content.EnumerateArray()
                    .Where(part => part.TryGetProperty("text", out _))
                    .Select(part => part.GetProperty("text").GetString())
                    .Where(value => !string.IsNullOrWhiteSpace(value)));
                return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
            }

            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("NEXO AI Gateway timed out. Falling back to deterministic CRM summaries.");
            return null;
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "NEXO AI Gateway request failed. Falling back to deterministic CRM summaries.");
            return null;
        }
        catch (JsonException exception)
        {
            logger.LogWarning(exception, "NEXO AI Gateway response could not be parsed.");
            return null;
        }
    }
}
