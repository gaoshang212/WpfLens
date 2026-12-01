using System.Globalization;
using WpfVisualTreeMcp.Shared;
using WpfVisualTreeMcp.Shared.Ipc;
using WpfVisualTreeMcp.Shared.Models;

namespace WpfVisualTreeMcp.Automation;

public static partial class CSharpWorkflowScriptExporter
{
    // Only validated operation names and SDK member names are emitted as code.
    // Recorded strings, including dictionary keys and selectors, are always literals.
    private static string FormatStep(WorkflowStep step)
    {
        var request = WorkflowCodec.ReadRequest(step.Action, step.Arguments);
        var target = step.Target == null ? "app" : $"({Element(step.Target)})";
        var root = step.Root == null ? null : "root: " + Element(step.Root);
        var operation = request switch
        {
            SetInputModeRequest r => Call("app.SetInputModeAsync", Quote(r.Mode)),
            ClickElementRequest r => Call(target + ".ClickAsync", r.Physical ? "physical: true" : null,
                r.ClickType is null or "single" ? null : "kind: ClickKind." + Title(r.ClickType), Named("position", Point(r.X, r.Y))),
            SetTextRequest r => Call(target + ".SetTextAsync", Quote(r.Text), r.Physical ? "physical: true" : null),
            SendKeysRequest r => Call(target + ".SendKeysAsync", Quote(r.Keys)),
            SelectItemRequest r => Call(target + ".SelectItemAsync", r.Index is int index ? Number(index) : Quote(r.ItemText!)),
            SetPropertyRequest r => Call(target + ".SetPropertyAsync", Quote(r.PropertyName), Quote(r.Value)),
            AssertElementRequest r => Call(target + ".AssertPropertyAsync", Quote(r.PropertyName), Quote(r.ExpectedValue)),
            RevertPropertyRequest r when r.All || step.Target == null =>
                Call("app.RevertPropertiesAsync", r.All ? "all: true" : null, Named("propertyName", Literal(r.PropertyName))),
            RevertPropertyRequest r => Call(target + ".RevertPropertyAsync", Literal(r.PropertyName)),
            FindElementsRequest r => Call("app.FindElementsAsync", Query(r.TypeName, r.ElementName, r.AutomationId, r.Text,
                r.PropertyFilter, r.VisibleOnly, r.MaxResults), root),
            FindElementsDeepRequest r => Call("app.FindElementsDeepAsync", Query(r.TypeName, r.ElementName, r.AutomationId, r.Text,
                r.PropertyFilter, r.VisibleOnly), root),
            WaitForElementRequest r => Call("app.WaitForElementAsync",
                Query(r.TypeName, r.ElementName, r.AutomationId, r.Text), "ElementCondition." + Title(r.Condition),
                r.TimeoutMs == 10000 ? null : "timeoutMs: " + Number(r.TimeoutMs),
                r.PollIntervalMs == 250 ? null : "pollIntervalMs: " + Number(r.PollIntervalMs), root),
            MousePointerRequest r when r.Options.Action == "move" => Call(target + ".MoveMouseAsync",
                Named("position", Point(r.Options.X, r.Options.Y)), "hoverMs: " + Number(r.Options.HoverMs)),
            MousePointerRequest r => Call(target + ".ScrollAsync", Number(r.Options.Delta), r.Options.Horizontal ? "horizontal: true" : null,
                Named("position", Point(r.Options.X, r.Options.Y))),
            DragRequest r => Drag(target, step.Destination, r.Options),
            TouchGestureRequest r => Touch(target, r.Options),
            ControlOperationRequest r => Control(target, r),
            _ => throw new NotSupportedException($"Cannot export C# for {step.Action}.")
        };
        if (request is WaitForElementRequest)
            return $"if (!(await {operation}).Matched)\n        throw new TimeoutException(\"Recorded wait condition was not satisfied.\");";
        return $"await {operation};";
    }

    private static string Element(ElementSelector s) => "await " + Call("Element", Quote(s.TypeName),
        Named("id", Literal(s.AutomationId)), Named("name", Literal(s.Name)), Named("text", Literal(s.Text)),
        s.Ancestor == null ? null : "ancestor: " + Element(s.Ancestor));

    private static string Query(string? type, string? name, string? id, string? text,
        Dictionary<string, string>? properties = null, bool visible = false, int max = 50) =>
        OptionalInitializer("ElementQuery", Member("TypeName", Literal(type)), Member("Name", Literal(name)), Member("AutomationId", Literal(id)),
            Member("Text", Literal(text)), visible ? "VisibleOnly = true" : null, max == 50 ? null : "MaxResults = " + Number(max),
            properties is not { Count: > 0 } ? null : "Properties = new() { " +
                string.Join(", ", properties.Select(p => $"[{Quote(p.Key)}] = {Quote(p.Value)}")) + " }")
        ?? "new ElementQuery()";

    private static string Drag(string target, ElementSelector? destination, DragOptions o)
    {
        var settings = OptionalInitializer("DragSettings", Member("Start", Point(o.StartX, o.StartY)), Member("Destination", Point(o.TargetX, o.TargetY)),
            o.Button == "left" ? null : "Button = MouseButton." + Title(o.Button), o.DurationMs == 500 ? null : "DurationMs = " + Number(o.DurationMs));
        return destination == null
            ? Call(target + ".DragByAsync", Number(o.DeltaX ?? 0), Number(o.DeltaY ?? 0), settings)
            : Call(target + ".DragToAsync", Element(destination), settings);
    }

    private static string Touch(string target, TouchGestureOptions o)
    {
        var settings = OptionalInitializer("TouchSettings", Member("Position", Point(o.X, o.Y)), Member("Radius", OptionalNumber(o.Radius)),
            o.DurationMs == null ? null : "DurationMs = " + Number(o.DurationMs.Value));
        return Call(target + ".TouchAsync", Quote(o.Gesture), settings,
            Named("deltaX", OptionalNumber(o.DeltaX)), Named("deltaY", OptionalNumber(o.DeltaY)),
            Named("scale", OptionalNumber(o.Scale)), Named("angleDegrees", OptionalNumber(o.AngleDegrees)));
    }

    private static string Control(string target, ControlOperationRequest r) => r.Operation switch
    {
        "check" => Call(target + ".SetCheckedAsync", r.Checked switch { true => "true", false => "false", null => "null" }),
        "expand" => target + ".ExpandAsync()",
        "collapse" => target + ".CollapseAsync()",
        "select" => Call(target + ".SelectItemsAsync", "[" + string.Join(", ", r.Items.Select(Item)) + "]",
            r.SelectionMode == "replace" ? null : "SelectionChange." + Title(r.SelectionMode)),
        "grid_info" => target + ".AsDataGrid().GetInfoAsync()",
        "grid_read" => Cell(target, r.Row!, r.Column!) + ".GetTextAsync()",
        "grid_edit" => Call(Cell(target, r.Row!, r.Column!) + ".SetTextAsync", Quote(r.Value!)),
        "grid_cell" => Cell(target, r.Row!, r.Column!) + ".AsElement().GetHandleAsync()",
        "tree_expand" => Node(target, r.Path) + ".ExpandAsync()",
        "tree_collapse" => Node(target, r.Path) + ".CollapseAsync()",
        "tree_select" => Node(target, r.Path) + ".SelectAsync()",
        "tree_node" => Node(target, r.Path) + ".AsElement().GetHandleAsync()",
        _ => throw new NotSupportedException($"Cannot export control operation {r.Operation}.")
    };

    private static string Item(ItemLocator item) => item.Index is int index ? Call("ItemLocator.At", Number(index))
        : item.Text != null ? Call("ItemLocator.ByText", Quote(item.Text))
        : Call("ItemLocator.ByKey", Quote(item.KeyProperty!), Literal(item.KeyValue) ?? "null");

    private static string Node(string target, List<ItemLocator> path) =>
        Call(target + ".AsTreeView().NodeBy", path.Select(Item).ToArray());

    private static string Cell(string target, ItemLocator row, ColumnLocator column)
    {
        var grid = target + ".AsDataGrid()";
        var selected = row.Index is int index ? Call(grid + ".Row", Number(index))
            : row.Text != null ? Call(grid + ".RowByText", Quote(row.Text))
            : Call(grid + ".RowByKey", Quote(row.KeyProperty!), Literal(row.KeyValue) ?? "null");
        return column.Index is int col ? Call(selected + ".Cell", Number(col))
            : column.Header != null ? Call(selected + ".Cell", Quote(column.Header))
            : Call(selected + ".CellByBinding", Quote(column.BindingPath!));
    }

    private static string? Point(double? x, double? y) => x.HasValue ? Call("new LocalPoint", Number(x.Value), Number(y!.Value)) : null;
    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string? OptionalNumber(double? value) => value.HasValue ? Number(value.Value) : null;
    private static string? Literal(string? value) => value == null ? null : Quote(value);
    private static string Title(string value) => char.ToUpperInvariant(value[0]) + value[1..];
    private static string? Named(string name, string? value) => value == null ? null : name + ": " + value;
    private static string? Member(string name, string? value) => value == null ? null : name + " = " + value;
    private static string Join(string?[] values) => string.Join(", ", values.Where(v => v != null));
    private static string Call(string name, params string?[] values) => name + "(" + Join(values) + ")";
    private static string? OptionalInitializer(string type, params string?[] values)
    {
        var members = Join(values);
        return members.Length == 0 ? null : "new " + type + " { " + members + " }";
    }
}
