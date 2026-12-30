using System.IO;
using System.Net;
using System.Net.Http;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>El servicio ha respondido con un error.</summary>
public sealed class ServiceException(int code, string text) : IOException(Tr($"el servicio ha respondido con el error {code}."))
{
    public int Code { get; } = code;

    /// <summary>Lo que ha contestado. No se muestra: no es fiable.</summary>
    public string Text { get; } = text;
}

/// <summary>
/// Única conexión del programa a internet, aparte de las pruebas de red. Solo admite el servicio de <see cref="ForumSearch"/> y el de <see cref="ReleaseCheck"/>,
/// no guarda cookies, no sigue redirecciones y nunca se usa como administrador.
/// </summary>
public sealed class ServiceClient(HttpMessageHandler? handler = null) : IReleaseClient
{
    // Los dos servicios rechazan a los programas que no se identifican.
    private const string UserAgent = "event-log-viewer/1.0";

    private readonly HttpClient client = new(handler ?? new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
    })
    {
        Timeout = TimeSpan.FromSeconds(10),
        MaxResponseContentBufferSize = 5_000_000,
    };

    /// <exception cref="IOException">No se ha podido consultar, con el motivo para el usuario.</exception>
    public Task<string> ReadForumAsync(Uri address, CancellationToken cancellation) => address.GetLeftPart(UriPartial.Path) == ForumSearch.Service
        ? ReadAsync(address, cancellation)
        : throw new ArgumentException(Tr("El programa no se conecta a esa dirección."), nameof(address));

    /// <summary>La última versión publicada de WinMessages. No dice cuál se está usando.</summary>
    public Task<string> ReadLatestAsync(CancellationToken cancellation) => ReadAsync(new Uri(ReleaseCheck.Service), cancellation);

    private async Task<string> ReadAsync(Uri address, CancellationToken cancellation)
    {
        if (Environment.IsPrivilegedProcess)
        {
            throw new IOException(Tr("como administrador el programa no se conecta a internet."));
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.Add("User-Agent", UserAgent);
            using var response = await client.SendAsync(request, cancellation);
            var text = await response.Content.ReadAsStringAsync(cancellation);
            return response.IsSuccessStatusCode ? text : throw new ServiceException((int)response.StatusCode, text);
        }
        catch (HttpRequestException)
        {
            throw new IOException(Tr("no hay conexión con el servicio."));
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new IOException(Tr("el servicio tarda demasiado en responder."));
        }
    }
}
