using System.IO;
using System.Text.Json;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Consulta a los foros.</summary>
public interface IForumClient
{
    /// <summary>Respuesta para el evento, o <c>null</c> si no hay ninguna clara.</summary>
    /// <exception cref="IOException">No se ha podido consultar, con el motivo para el usuario.</exception>
    Task<ForumAnswer?> AskAsync(EventEntry entry, CancellationToken cancellation);
}

/// <summary>Consulta a los foros de <see cref="ForumSearch"/> cuando el usuario pulsa el botón.</summary>
public sealed class ForumClient(ServiceClient service, TimeProvider? clock = null) : IForumClient
{
    private readonly TimeProvider clock = clock ?? TimeProvider.System;

    // Lo ya consultado no se vuelve a pedir: el número de consultas al día es limitado.
    private readonly Dictionary<Uri, ForumAnswer?> known = [];
    private DateTimeOffset waitUntil;

    public async Task<ForumAnswer?> AskAsync(EventEntry entry, CancellationToken cancellation)
    {
        foreach (var forum in ForumSearch.Forums)
        {
            if (ForumSearch.For(entry, forum) is not { } address)
            {
                return null;
            }

            if (!known.TryGetValue(address, out var answer))
            {
                var text = await ReadAsync(address, cancellation);
                answer = await Task.Run(() => Choose(text, forum, entry), cancellation);
                known[address] = answer;
            }

            if (answer is not null)
            {
                return answer;
            }
        }

        return null;
    }

    // Un texto dañado puede fallar también al leerlo, no solo al interpretar el JSON.
    private static ForumAnswer? Choose(string text, Forum forum, EventEntry entry)
    {
        try
        {
            return ForumSearch.Choose(text, forum, entry);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            throw new IOException(Tr("no se entiende la respuesta del servicio."));
        }
    }

    private async Task<string> ReadAsync(Uri address, CancellationToken cancellation)
    {
        if (clock.GetUtcNow() < waitUntil)
        {
            throw new IOException(Tr("el servicio pide esperar un poco. Vuelve a intentarlo en un minuto."));
        }

        try
        {
            var text = await service.ReadForumAsync(address, cancellation);
            ReadBackoff(text);
            return text;
        }
        catch (ServiceException error) when (error.Text.Contains("throttle", StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException(Tr("se ha llegado al límite de consultas del servicio. Prueba más tarde."));
        }
    }

    // El servicio puede pedir unos segundos de espera antes de la siguiente consulta.
    private void ReadBackoff(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("backoff", out var value) && value.TryGetInt32(out var seconds))
            {
                waitUntil = clock.GetUtcNow().AddSeconds(seconds);
            }
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            throw new IOException(Tr("no se entiende la respuesta del servicio."));
        }
    }
}
