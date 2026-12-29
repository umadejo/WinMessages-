using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Muestra por qué no se ha admitido lo escrito.</summary>
public interface IInputWarning
{
    string InputWarning { get; set; }
}

/// <summary>Impide teclear o pegar en un campo lo que <see cref="ProbeInput"/> no admite.</summary>
public static class InputGuard
{
    public static readonly DependencyProperty FieldProperty =
        DependencyProperty.RegisterAttached("Field", typeof(ProbeField?), typeof(InputGuard), new PropertyMetadata(null, OnFieldChanged));

    public static ProbeField? GetField(DependencyObject item) => (ProbeField?)item.GetValue(FieldProperty);

    public static void SetField(DependencyObject item, ProbeField? value) => item.SetValue(FieldProperty, value);

    private static void OnFieldChanged(DependencyObject item, DependencyPropertyChangedEventArgs e)
    {
        if (item is not TextBox box || e.OldValue is not null)
        {
            return;
        }

        // El aviso se queda hasta salir del campo: lo escrito puede ser distinto de lo que se quería, como 6553 por 65536.
        box.LostKeyboardFocus += (_, _) => Warn(box, "");

        // Soltar texto arrastrado no pasa por el teclado ni por el portapapeles.
        box.AllowDrop = false;
        box.PreviewTextInput += (_, args) => args.Handled = !Accepts(box, args.Text);

        // El espacio no llega a PreviewTextInput.
        box.PreviewKeyDown += (_, args) => args.Handled = args.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None && !Accepts(box, " ");
        DataObject.AddPastingHandler(box, (_, args) =>
        {
            args.CancelCommand();
            if (args.DataObject.GetData(DataFormats.UnicodeText) is string text && Accepts(box, text = text.Trim()))
            {
                box.SelectedText = text;
                box.Select(box.SelectionStart + text.Length, 0);
            }
        });
    }

    private static bool Accepts(TextBox box, string added)
    {
        var problem = ProbeInput.Reject(
            GetField(box)!.Value,
            box.Text.Remove(box.SelectionStart, box.SelectionLength).Insert(box.SelectionStart, added));
        if (problem is not null)
        {
            Warn(box, problem);
        }

        return problem is null;
    }

    private static void Warn(TextBox box, string text)
    {
        if (box.DataContext is IInputWarning panel)
        {
            panel.InputWarning = text;
        }
    }
}
