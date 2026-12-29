using System.Windows.Markup;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Texto de la ventana en el idioma en uso: <c>Text="{app:Tr 'Leyendo…'}"</c>. Es <see cref="Texts.Tr(string)"/> para el XAML.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TrExtension(string text) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => Languages.Translate(text);
}
