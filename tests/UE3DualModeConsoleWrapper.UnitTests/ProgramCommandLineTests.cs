// Copyright (C) 2026 Tuomo Kriikkula
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU Affero General Public License as published
// by the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU Affero General Public License for more details.
//
// You should have received a copy of the GNU Affero General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.

using Xunit;

namespace UE3DualModeConsoleWrapper.UnitTests;

[Trait("Category", "Unit")]
[Trait("Area", "CLI")]
public sealed class ProgramCommandLineTests
{
    [Theory]
    [InlineData(false, null, false)]
    [InlineData(false, "", false)]
    [InlineData(false, "1", true)]
    [InlineData(false, " ", true)]
    [InlineData(true, null, true)]
    [InlineData(true, "", true)]
    public void MapsNoColorAndEnvironmentConfiguration(
        bool optionRequested,
        string? environmentValue,
        bool expected)
    {
        Assert.Equal(
            expected,
            ConsoleColorPolicy.ShouldDisable(
                optionRequested,
                environmentValue));
    }

    [Fact]
    [Trait("Status", "TODO")]
    public void MapsParseRuntimeAndCancellationExitCodes()
    {
        // TODO: Cover exit codes 2, 1, target codes, and 130.
        Assert.Fail("TODO: Verify documented exit-code mapping.");
    }
}