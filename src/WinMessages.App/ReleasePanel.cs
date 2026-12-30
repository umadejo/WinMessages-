using System.IO;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Consulta la última versión publicada.</summary>
public interface IReleaseClient
{
    /// <returns>La respuesta tal cual: no es fiable.</returns>
    /// <exception cref="IOException">No se ha podido consultar, con el motivo para el usuario.</exception>
    Task<string> ReadLatestAsync(CancellationToken cancellation);
}

/// <summary>Lógica de la ventana que busca una versión nueva. Solo consulta cuando el usuario pulsa el botón, y no descarga nada.</summary>
public sealed class ReleasePanel(IReleaseClient client, IBrowser browser, Version current)
{
    private CancellationTokenSource? running;

    /// <summary>Hay algo nuevo que enseñar.</summary>
    public event Action? Changed;

    public string Title { get; private set; } = "";

    public string Text { get; private set; } = "";

    /// <summary>Hay una versión nueva, o no se ha podido saber.</summary>
    public bool IsWarning { get; private set; }

    /// <summary>Se puede ir a la página: hay una versión nueva, o conviene mirarlo a mano.</summary>
    public bool OffersPage { get; private set; }

    public bool IsBusy => running is not null;

    public async Task CheckAsync()
    {
        if (IsBusy)
        {
            return;
        }

        using var cancellation = running = new CancellationTokenSource();
        Show(Tr("Consultando…"), "", isWarning: false, offersPage: false);
        try
        {
            var latest = ReleaseCheck.Read(await client.ReadLatestAsync(cancellation.Token));
            var isNewer = ReleaseCheck.IsNewer(latest, current);
            running = null;
            Show(ReleaseCheck.Describe(latest, current), isNewer ? Steps : Tr("No hace falta hacer nada."), isNewer, isNewer);
        }
        catch (OperationCanceledException)
        {
            running = null;
            Show(Tr("Consulta cancelada."), "", isWarning: false, offersPage: false);
        }
        catch (Exception error)
        {
            running = null;
            Show(Tr("No se ha podido consultar si hay una versión nueva."), Tr($"Motivo: {Explain(error)}\nPuedes mirarlo tú en la página de descarga."), isWarning: true, offersPage: true);
        }
    }

    public void Cancel() => running?.Cancel();

    public void OpenPage()
    {
        try
        {
            browser.Open(ReleaseCheck.Page);
        }
        catch (Exception error)
        {
            Show(Title, Tr($"No se puede abrir el navegador: {LineFormatter.ToSingleLine(error.Message)}\nEscribe esta dirección en él: {ReleaseCheck.Page}"), isWarning: true, OffersPage);
        }
    }

    private static string Steps => Tr("Para cambiarla:\n1. Pulsa Abrir la página de descarga y baja el ZIP.\n2. Antes de extraerlo, compruébalo con Comprobar programa… y Comprobar un ZIP…\n3. Si tienes activados el registro o las cuotas guardadas, desactívalos, y cierra WinMessages.\n4. Extrae el ZIP encima de la carpeta actual y vuelve a activar lo que tenías.");

    private static string Explain(Exception error) => error switch
    {
        // GitHub admite 60 consultas por hora desde la misma conexión.
        ServiceException { Code: 403 or 429 } => Tr("se ha llegado al límite de consultas del servicio. Prueba más tarde."),
        ServiceException { Code: 404 or >= 300 and < 400 } => Tr("la página del programa ya no está donde estaba."),
        IOException or InvalidDataException => error.Message,
        _ => LineFormatter.ToSingleLine(error.GetBaseException().Message),
    };

    private void Show(string title, string text, bool isWarning, bool offersPage)
    {
        (Title, Text, IsWarning, OffersPage) = (title, text, isWarning, offersPage);
        Changed?.Invoke();
    }
}
