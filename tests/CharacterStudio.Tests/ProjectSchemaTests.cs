using System.Text.Json;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;
public class ProjectSchemaTests
{
    [Fact] public void EditingModelKeepsUnsignedPaletteSignedControlAndRawMouthBytes()
    {
        var p = new CharacterProject { Metadata = new() { Width=2, Height=1, TransparentIndex=7, Palette=[0xff112233] },
            Animations=[new() { Name="MixedCase", StoredName="MIXEDCASE", Frames=[new() { ExitFrame=-2, SoundSentinel=-2, DurationTicks=0, MouthRecords=new byte[14], Branches=[0x00640001] }] }] };
        var copy=JsonSerializer.Deserialize<CharacterProject>(JsonSerializer.Serialize(p))!;
        copy.Animations[0].Frames[0].DurationTicks=10;
        Assert.Equal(0,p.Animations[0].Frames[0].DurationTicks);
        Assert.Equal(-2,copy.Animations[0].Frames[0].ExitFrame);
        Assert.Equal(0xff112233u,copy.Metadata.Palette[0]);
        Assert.Equal(14,copy.Animations[0].Frames[0].MouthRecords.Length);
    }
}
