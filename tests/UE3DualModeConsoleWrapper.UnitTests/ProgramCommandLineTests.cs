using Xunit;

namespace UE3DualModeConsoleWrapper.UnitTests;

[Trait("Category", "Unit")]
[Trait("Area", "CLI")]
[Trait("Status", "TODO")]
public sealed class ProgramCommandLineTests
{
    [Fact]
    public void MapsNoColorAndEnvironmentConfiguration()
    {
        // TODO: Cover --no-color and NO_COLOR with an isolated environment.
        Assert.Fail("TODO: Verify color-disable configuration.");
    }

    [Fact]
    public void MapsParseRuntimeAndCancellationExitCodes()
    {
        // TODO: Cover exit codes 2, 1, target codes, and 130.
        Assert.Fail("TODO: Verify documented exit-code mapping.");
    }
}
