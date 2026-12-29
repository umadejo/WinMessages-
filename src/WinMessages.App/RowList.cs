using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace WinMessages.App;

/// <summary>Filas de la lista. Añade y quita bloques con un solo aviso, porque un grupo puede tener miles de eventos.</summary>
public sealed class RowList<T>(IEnumerable<T> rows) : ObservableCollection<T>(rows)
{
    public void Replace(IEnumerable<T> rows)
    {
        var items = (List<T>)Items;
        items.RemoveRange(0, items.Count);
        items.AddRange(rows);
        NotifyReset();
    }

    public void InsertBlock(int index, IEnumerable<T> rows)
    {
        ((List<T>)Items).InsertRange(index, rows);
        NotifyReset();
    }

    public void RemoveBlock(int index, int count)
    {
        ((List<T>)Items).RemoveRange(index, count);
        NotifyReset();
    }

    private void NotifyReset()
    {
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
