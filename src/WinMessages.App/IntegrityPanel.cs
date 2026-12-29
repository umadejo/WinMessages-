using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Lógica de la ventana que comprueba si una copia del programa es auténtica.</summary>
public sealed class IntegrityPanel
{
    private readonly Func<string, CancellationToken, IntegrityResult> check;
    private CancellationTokenSource? running;

    public IntegrityPanel(Func<string, CancellationToken, IntegrityResult>? check = null) =>
        this.check = check ?? ((path, cancellation) => IntegrityChecker.Check(path, cancellation));

    /// <summary>Hay algo nuevo que enseñar.</summary>
    public event Action? Changed;

    public string Title { get; private set; } = "";

    public string Text { get; private set; } = "";

    public bool IsWarning { get; private set; }

    public bool IsBusy => running is not null;

    /// <param name="path">Carpeta o ZIP, o <c>null</c> para comprobar el propio programa.</param>
    public async Task CheckAsync(string? path = null)
    {
        if (IsBusy)
        {
            return;
        }

        using var cancellation = running = new CancellationTokenSource();
        (Title, Text, IsWarning) = (Tr("Comprobando…"), "", false);
        Changed?.Invoke();
        try
        {
            var result = await Task.Run(() => check(path ?? AppContext.BaseDirectory, cancellation.Token));
            (Title, Text, IsWarning) = (IntegrityReport.Title(result), IntegrityReport.Text(result, typeof(IntegrityPanel).Assembly.GetName().Version, path is null), !result.IsGood);
        }
        catch (OperationCanceledException)
        {
            Title = Tr("Comprobación cancelada.");
        }
        catch (Exception error)
        {
            (Title, Text, IsWarning) = (Tr("No se ha podido comprobar."), LineFormatter.ToSingleLine(error.GetBaseException().Message), true);
        }

        running = null;
        Changed?.Invoke();
    }

    public void Cancel() => running?.Cancel();
}
