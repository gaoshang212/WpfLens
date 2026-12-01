using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using WpfVisualTreeMcp.Shared;
using WpfVisualTreeMcp.Shared.Models;

namespace WpfVisualTreeMcp.Automation;

/// <summary>Generate an editable, single-file C# program from a recorded workflow.</summary>
public static partial class CSharpWorkflowScriptExporter
{
    internal static string PackageVersion => typeof(WpfApplication).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    // JSON string escaping also gives us a quoted C# literal. Keep printable non-ASCII text readable.
    private static readonly JsonSerializerOptions LiteralOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static string Quote(string text) => JsonSerializer.Serialize(text, LiteralOptions);

    public static string Export(RecordedWorkflow workflow)
    {
        WorkflowCodec.Validate(workflow);
        var steps = string.Join("\n    ", workflow.Steps.Select(FormatStep));
        bool switchesMode = workflow.HasInputModeSwitch();
        if (switchesMode && workflow.Steps[0].Action != "SetInputMode")
            steps = "await app.SetInputModeAsync(\"foreground\");\n    " + steps;
        return $$"""
            #:package WpfLens.Automation@{{PackageVersion}}
            #:property JsonSerializerIsReflectionEnabledByDefault=true

            using WpfVisualTreeMcp.Automation;
            using WpfVisualTreeMcp.Shared.Models;

            var path = Environment.GetEnvironmentVariable("WPF_TEST_APP")
                ?? throw new InvalidOperationException("Set WPF_TEST_APP to the full path of the application executable.");
            await using var app = await WpfApplication.LaunchAsync(new LaunchOptions { FileName = path });

            if ((await app.GetRecordingAsync()).Active)
            {
                Console.Error.WriteLine("Stop the active recording before running the replay.");
                return 1;
            }
            try
            {
                {{steps}}
                Console.WriteLine("Replay completed.");
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
            {{(switchesMode ? "finally { await app.SetInputModeAsync(\"foreground\"); }" : "")}}

            {{(workflow.Steps.Any(s => s.Target != null || s.Root != null || s.Destination != null) ? ElementHelper : "")}}
            """;
    }

    private const string ElementHelper = """

        async Task<WpfElement> Element(string type, string? id = null, string? name = null, string? text = null, WpfElement? ancestor = null)
        {
            var query = new ElementQuery { TypeName = type, AutomationId = id, Name = name, Text = text };
            var found = await app.FindElementsDeepAsync(query, ancestor);
            if (found.Count >= 100000 || found.Count != found.Elements.Count)
                throw new InvalidOperationException("Incomplete search for " + type);
            string? root = ancestor == null ? null : await ancestor.GetHandleAsync();
            var matches = found.Elements.Where(e => e.Handle != root && e.TypeName == type &&
                (id == null || e.AutomationId == id) && (name == null || e.Name == name)).ToArray();
            if (matches.Length != 1)
                throw new InvalidOperationException($"Expected one {type} ({id ?? name ?? text}), found {matches.Length}.");
            return app.ByHandle(matches[0].Handle);
        }
        """;
}
