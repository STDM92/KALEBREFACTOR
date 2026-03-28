using KALEB.Workspace;

using Microsoft.Extensions.DependencyInjection;

namespace KALEB.Domain.Tests;

public class WorkspaceV3SmokeTest
{
    [Fact]
    public async Task Can_load_workspace_v3()
    {
        var services = new ServiceCollection();

        services.AddSingleton(new WorkspaceOptions
        {
            DropOffPoint = new WorkspaceOptions.DropOffOptions { X = 0, Y = 0 }
        });

        services.AddSingleton<IWorkspaceLoader, JsonWorkspaceLoader>();

        var sp = services.BuildServiceProvider();
        var loader = sp.GetRequiredService<IWorkspaceLoader>();

        var ws = await loader.LoadJsonToWorkspace(@"C:\path\to\snapshot.json");

        Assert.True(ws.StacksById.Count > 0);
    }
}
