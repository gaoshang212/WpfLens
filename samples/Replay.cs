#:package WpfLens.Automation@0.24.0
#:property JsonSerializerIsReflectionEnabledByDefault=true

using WpfVisualTreeMcp.Automation;

var path = Environment.GetEnvironmentVariable("WPF_TEST_APP")
    ?? throw new InvalidOperationException("Set WPF_TEST_APP to the full path of the application executable.");
await using var app = await WpfApplication.LaunchAsync(new LaunchOptions { FileName = path });

await app.ByAutomationId("test.load").ClickAsync();
await app.ByAutomationId("test.status").WaitForTextAsync("loaded");
Console.WriteLine("SampleWpfApp reported loaded.");
