using System.Windows.Input;

namespace EasyBI.Wpf.Editor;

/// <summary>A command of the application in the bar of a <see cref="ReportEditor"/> (<see cref="CommandPlace.Toolbar"/>), as its template shows it.</summary>
public sealed class CommandButton
{
    internal CommandButton(EditorCommand definition, ICommand command) => (Definition, Command) = (definition, command);

    /// <summary>The command as the application describes it.</summary>
    public EditorCommand Definition { get; }

    /// <summary>What the button shows, in the language of the moment.</summary>
    public string Caption => Definition.Caption.ToString();

    /// <summary>Its tooltip; null for none.</summary>
    public string? Description => Definition.Description?.ToString();

    /// <summary>Picks the command, for the visual selected on the page.</summary>
    public ICommand Command { get; }
}
