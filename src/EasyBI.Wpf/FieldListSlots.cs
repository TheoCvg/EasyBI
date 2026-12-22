namespace EasyBI.Wpf;

/// <summary>
/// Names of the <see cref="Slot"/>s of a <see cref="FieldList"/>. Their content takes the data context of the field
/// list (the <see cref="Designer.DesignerContext"/> in a designer, the application's elsewhere). The sections are
/// vertical: before is above them, after below them.
/// </summary>
public static class FieldListSlots
{
    /// <summary>The "Model" header and the model picker.</summary>
    public const string Model = "FieldList.Model";

    /// <summary>The models and their fields, in a tree (<see cref="FieldList.IsTree"/>): instead of the model, the columns, the hierarchies, the measures and the button adding one.</summary>
    public const string Tree = "FieldList.Tree";

    /// <summary>The box searching the fields by caption.</summary>
    public const string Search = "FieldList.Search";

    /// <summary>The "Columns" header and the list of columns.</summary>
    public const string Columns = "FieldList.Columns";

    /// <summary>The "Hierarchies" header and the list of the hierarchies of the model and of the report, and the button adding one.</summary>
    public const string Hierarchies = "FieldList.Hierarchies";

    /// <summary>The "Measures" header and the list of measures.</summary>
    public const string Measures = "FieldList.Measures";

    /// <summary>The button adding a calculated measure.</summary>
    public const string AddMeasureButton = "FieldList.AddMeasureButton";

    /// <summary>The "Variables" header, the list of the report's variables and the buttons adding one.</summary>
    public const string Variables = "FieldList.Variables";
}
