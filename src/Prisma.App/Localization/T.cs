using System.Windows.Markup;

namespace Prisma.App.Localization;

/// <summary>
/// Texto traducido en XAML: <c>Text="{l:T 'Iniciar con Windows'}"</c>. La clave es el texto en español;
/// la traducción sale de <see cref="Prisma.Core.Localization.L"/>, que se carga antes de abrir cualquier ventana.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class T : MarkupExtension
{
    public T() { }
    public T(string text) => Text = text;

    [ConstructorArgument("text")]
    public string Text { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Text);
}
