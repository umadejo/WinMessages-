using WinMessages.Core;

namespace WinMessages.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        NativeLibraries.OnlyFromWindows();

        // Copia elevada: hace un solo cambio en el cortafuegos y termina. Va antes de tocar WPF, cuyas bibliotecas
        // se extraen a la carpeta temporal del usuario, donde otro programa podría cambiarlas.
        if (args is [FirewallCommand.Switch, ..])
        {
            return FirewallStore.Apply(args);
        }

        // Copia elevada: cuenta los bytes de cada proceso para la ventana y termina con ella.
        if (args is [TrafficCommand.Switch, ..])
        {
            return NetworkTrace.Run(args);
        }

        // Copia elevada: cuenta en qué archivos escribe cada proceso y termina con la ventana.
        if (args is [FileWriteCommand.Switch, ..])
        {
            return FileTrace.Run(args);
        }

        // Copia elevada: lee quién ocupa la caché, se lo dice a la ventana y termina.
        if (args is [CacheCommand.Switch, ..])
        {
            return CacheTrace.Run(args);
        }

        // Copia elevada: lee las excepciones de Microsoft Defender, o cambia una, y termina.
        if (args is [DefenderCommand.Switch, ..])
        {
            return DefenderStore.Run(args);
        }

        // Copia elevada: cambia un ahorro de energía de una tarjeta de red y termina.
        if (args is [AdapterCommand.Switch, ..])
        {
            return AdapterStore.Apply(args);
        }

        // La tarea programada: anota el consumo hasta que se le pide que pare.
        if (args is [JournalRecorder.Switch])
        {
            return JournalRecorder.Run();
        }

        // La otra tarea programada: pone las cuotas guardadas hasta que se le pide que pare.
        if (args is [QuotaKeeper.Switch])
        {
            return QuotaKeeper.Run();
        }

        // La tarea de las versiones anteriores a la 3.32.0: toma una muestra de los recursos y termina.
        if (args is [ResourceRecorder.Switch])
        {
            return ResourceRecorder.Run();
        }

        return RunWindow();
    }

    // Aparte, para que WPF no se cargue al preparar Main.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int RunWindow()
    {
        return new App().Run();
    }
}
