using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Audorix.Ruentis.Application.Ai;

namespace Audorix.Ruentis.Infrastructure.AI;

/// <summary>Search by meaning (Phase 175), through OpenAI's interface for embeddings. Claude has none.</summary>
internal sealed class AiEmbeddingClient(IHttpClientFactory clients) : IAiEmbeddingClient
{
    /// <summary>64 texts of 4,096 numbers, written out.</summary>
    private const long MaxAnswerBytes = 16 * 1024 * 1024;

    public Task<AiEmbeddings> EmbedAsync(AiTextProvider provider, IReadOnlyList<string> texts, CancellationToken cancellationToken) =>
        AiRequests.RunAsync(clients, provider, async (http, ct) =>
        {
            using var body = await AiRequests.PostAsync(http, provider, "/embeddings", new { model = provider.Model, input = texts }, MaxAnswerBytes, ct).ConfigureAwait(false);
            var tokens = AiRequests.Count(body.RootElement, "prompt_tokens") ?? AiRequests.Estimate(texts.Sum(t => (long)t.Length));
            try
            {
                var vectors = new float[texts.Count][];
                var position = 0;
                foreach (var item in body.RootElement.GetProperty("data").EnumerateArray())
                {
                    var index = item.TryGetProperty("index", out var given) ? given.GetInt32() : position;
                    vectors[index] = ToLengthOne(item.GetProperty("embedding").EnumerateArray().Select(n => n.GetSingle()).ToArray());
                    position++;
                }

                if (position == texts.Count && vectors.All(v => v is { Length: > 0 } && v.Length == vectors[0].Length && v.All(float.IsFinite)))
                {
                    var space = SHA256.HashData(Encoding.UTF8.GetBytes($"{provider.Endpoint.AbsoluteUri}\n{provider.Model}\n{vectors[0].Length}"));
                    return new AiEmbeddings(vectors, Convert.ToHexStringLower(space.AsSpan(0, 8)), tokens);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException or FormatException)
            {
                // Said below, with what it cost.
            }

            throw new AiException("ai_response_invalid", tokens);
        }, cancellationToken);

    private static float[] ToLengthOne(float[] vector)
    {
        var length = (float)Math.Sqrt(vector.Sum(n => (double)n * n));
        return Array.ConvertAll(vector, n => n / length); // Only zeros: not finite, and refused.
    }
}
