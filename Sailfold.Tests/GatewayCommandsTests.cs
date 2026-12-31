using Sailfold.Gateway;

namespace Sailfold.Tests;

/// <summary>The command dispatcher leaves ordinary host and OpenAPI startup to the composition root.</summary>
public sealed class GatewayCommandsTests
{
    [Fact]
    public async Task No_arguments_leave_normal_host_startup_to_program()
    {
        Assert.False(await GatewayCommands.TryRunAsync([]));
    }

    [Theory]
    [InlineData("--openapi")]
    [InlineData("--unrecognized")]
    public async Task Non_command_arguments_are_not_consumed(string argument)
    {
        Assert.False(await GatewayCommands.TryRunAsync([argument]));
    }
}
