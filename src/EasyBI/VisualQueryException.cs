namespace EasyBI;

/// <summary>
/// A visual asks for something that has no right answer. Its message is written for the end user, in their language: a visual
/// shows it in place of its content. A model may throw it too.
/// </summary>
public sealed class VisualQueryException(string message) : InvalidOperationException(message);
