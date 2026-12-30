using System.Collections.ObjectModel;

namespace WinMessages.App;

/// <summary>Fila de una lista en vivo. Cambia por dentro con cada medida, para que la lista no pierda la elección ni el teclado.</summary>
public sealed class LiveItem<T>(T row) : Observable
{
    private T row = row;

    public T Row
    {
        get => row;
        set => Set(ref row, value);
    }
}

/// <summary>Programas en vivo, uno por nombre. Es siempre la misma lista, para que la ventana conserve el orden por columnas.</summary>
public sealed class LiveList<T>(Func<T, string> getName) : ObservableCollection<LiveItem<T>>
{
    /// <summary>Con el ratón encima, las filas cambian de valor pero no de sitio: si no, se pulsaría en otra.</summary>
    public bool HoldsOrder { get; set; }

    /// <summary>Se están moviendo las filas: lo que la lista de la ventana diga de la elección no es del usuario.</summary>
    public bool IsPlacing { get; private set; }

    public LiveItem<T>? Find(string? name) => this.FirstOrDefault(item => IsSame(item, name));

    /// <summary>Mueve las filas en vez de cambiarlas por otras.</summary>
    public void Place(IReadOnlyList<T> rows)
    {
        IsPlacing = true;
        var names = rows.Select(getName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var index = Count - 1; index >= 0; index--)
        {
            if (!names.Contains(getName(this[index].Row)))
            {
                RemoveAt(index);
            }
        }

        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var place = 0;
            while (place < Count && !IsSame(this[place], getName(row)))
            {
                place++;
            }

            if (place == Count)
            {
                Insert(HoldsOrder ? place : index, new(row));
                continue;
            }

            if (!Equals(this[place].Row, row))
            {
                this[place].Row = row;
            }

            if (place != index && !HoldsOrder)
            {
                Move(place, index);
            }
        }

        IsPlacing = false;
    }

    private bool IsSame(LiveItem<T> item, string? name) => getName(item.Row).Equals(name, StringComparison.OrdinalIgnoreCase);
}
