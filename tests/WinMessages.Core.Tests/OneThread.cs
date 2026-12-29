using System.Collections.Concurrent;

namespace WinMessages.Core.Tests;

/// <summary>
/// Ejecuta una prueba en un solo hilo, como la ventana. Sin esto, lo que sigue a cada espera puede ir en otro hilo,
/// y dos partes de un mismo panel tocan a la vez una lista que en la ventana nunca comparten.
/// </summary>
internal sealed class OneThread : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback Action, object? State)> pending = [];

    public static Task RunAsync(Func<Task> test) => Task.Run(() =>
    {
        var previous = Current;
        var context = new OneThread();
        SetSynchronizationContext(context);
        try
        {
            var task = test();
            task.ContinueWith(_ => context.Post(_ => { }, null), TaskScheduler.Default);
            while (!task.IsCompleted)
            {
                var (action, state) = context.pending.Take();
                action(state);
            }

            task.GetAwaiter().GetResult();
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
    });

    public override void Post(SendOrPostCallback d, object? state) => pending.Add((d, state));
}
