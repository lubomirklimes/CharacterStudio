using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;
public class ImageEncoderTests
{
    [Theory] [InlineData(0)] [InlineData(1)] [InlineData(7)] [InlineData(64)] [InlineData(65)] [InlineData(576)] [InlineData(577)] [InlineData(4672)] [InlineData(4097)] [InlineData(65537)]
    public void LiteralRandomRepeatPaddingAndBitBoundariesRoundtrip(int size)
    {
        var random=new Random(1701+size);var bytes=new byte[size];random.NextBytes(bytes);
        Assert.Equal(bytes,ImageCompression.Decode(AcsImageEncoder.Encode(bytes),size));
        Array.Fill(bytes,(byte)0xab);var packed=AcsImageEncoder.Encode(bytes);Assert.Equal(bytes,ImageCompression.Decode(packed,size));
        Assert.Equal(packed,AcsImageEncoder.Encode(bytes));if(size>64)Assert.True(packed.Length<size);
    }
    [Fact] public void OverlappingRunsAndAllLocalDistanceClassesDecodeExactly()
    {
        foreach(int distance in new[]{1,2,63,64,65,575,576,577,4096,4672})
        {
            var data=new byte[distance+10000];new Random(distance).NextBytes(data);
            for(int i=distance;i<data.Length;i++)data[i]=data[i-distance];
            Assert.Equal(data,ImageCompression.Decode(AcsImageEncoder.Encode(data),data.Length));
        }
    }
    [Fact] public void LongRunSplittingAndSeededInputsAreBounded()
    {
        byte[] million=new byte[1_000_000];Assert.Equal(million,ImageCompression.Decode(AcsImageEncoder.Encode(million),million.Length));
        var random=new Random(93);
        for(int i=0;i<100;i++){byte[] b=new byte[random.Next(1,10000)];random.NextBytes(b);Assert.Equal(b,ImageCompression.Decode(AcsImageEncoder.Encode(b),b.Length));}
    }
    [Fact] public void OutputAndInputLimitsAndCancellationRejectBeforePublication()
    {
        Assert.Throws<AcsFormatException>(()=>AcsImageEncoder.Encode(new byte[ImageCompression.MaxDecodedBytes+1]));
        Assert.Throws<AcsFormatException>(()=>AcsImageEncoder.Encode(new byte[100],9));
        using var cancel=new CancellationTokenSource();cancel.Cancel();Assert.Throws<OperationCanceledException>(()=>AcsImageEncoder.Encode([1,2],cancellation:cancel.Token));
    }
}
