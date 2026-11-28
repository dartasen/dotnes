using Xunit.Abstractions;

namespace dotnes.tests;

public class RamVramBufferExecutionTests(ITestOutputHelper output) : ExecutionTests(output)
{
    [Theory]
    [InlineData("count = 3", 3, 3, 0)]
    [InlineData("count++", 4, 5, 0)]
    [InlineData("(byte)(count + 1)", 5, 4, 0)]
    [InlineData("(byte)(count + Next())", 5, 4, 1)]
    public void VramReadPreservesSizeEvaluation(string expression, int length, int countAfter, int calls)
    {
        var cpu = ExecuteProgram($$"""
            byte[] buffer = new byte[7];
            for (byte i = 0; i < 7; i++) buffer[i] = 77;
            byte count = peek(0x6010);
            vram_read(buffer, {{expression}});
            byte first = buffer[0];
            byte third = buffer[2];
            byte fourth = buffer[3];
            byte fifth = buffer[4];
            byte sixth = buffer[5];
            poke(0x6000, first);
            poke(0x6001, third);
            poke(0x6002, fourth);
            poke(0x6003, fifth);
            poke(0x6004, sixth);
            poke(0x6005, count);
            test_stop(); while (true) ;
            static extern void test_stop();
            static byte Next()
            {
                State.Calls++;
                poke(0x6006, State.Calls);
                return 1;
            }
            static class State { public static byte Calls; }
            """, cpu =>
        {
            cpu.Memory[0x2007] = 0x45;
            cpu.Memory[0x6010] = 4;
        });
        Assert.Equal(new byte[]
        {
            0x45, 0x45, length > 3 ? (byte)0x45 : (byte)77,
            length > 4 ? (byte)0x45 : (byte)77, 77
        }, cpu.Memory[0x6000..0x6005]);
        Assert.Equal(countAfter, cpu.Memory[0x6005]);
        Assert.Equal(calls, cpu.Memory[0x6006]);
        Assert.Equal(Cpu6502.SoftwareStackTop, cpu.SoftwareStackPointer);
        Assert.Equal(0xFD, cpu.SP);
    }

    [Fact]
    public void VramReadPreservesWordSizePostIncrementAcrossByteBoundary()
    {
        var cpu = ExecuteProgram("""
            byte[] buffer = new byte[257];
            buffer[255] = 77;
            set_vram_update(buffer);
            ushort count = 255;
            vram_read(buffer, count++);
            byte low = (byte)count;
            byte high = (byte)(count >> 8);
            poke(0x6000, low);
            poke(0x6001, high);
            test_stop(); while (true) ;
            static extern void test_stop();
            """, cpu => cpu.Memory[0x2007] = 0x45);
        ushort address = (ushort)(cpu.Memory[0x04] | (cpu.Memory[0x05] << 8));
        Assert.InRange(address, NESConstants.LocalStackBase, (ushort)(0x800 - 257));
        Assert.All(cpu.Memory[address..(address + 255)], value => Assert.Equal(0x45, value));
        Assert.Equal(77, cpu.Memory[address + 255]);
        Assert.Equal(new byte[] { 0, 1 }, cpu.Memory[0x6000..0x6002]);
        Assert.Equal(Cpu6502.SoftwareStackTop, cpu.SoftwareStackPointer);
        Assert.Equal(0xFD, cpu.SP);
    }

    [Fact]
    public void ConstantNametableAddressRetainsItsHighByteInHelperLocal()
    {
        var cpu = ExecuteProgram("""
            Store();
            test_stop(); while (true) ;
            static extern void test_stop();
            static void Store()
            {
                ushort address = NTADR_A(0, 4);
                byte low = (byte)address;
                byte high = (byte)(address >> 8);
                poke(0x6000, low);
                poke(0x6001, high);
            }
            """);
        Assert.Equal(new byte[] { 0x80, 0x20 }, cpu.Memory[0x6000..0x6002]);
        Assert.Equal(Cpu6502.SoftwareStackTop, cpu.SoftwareStackPointer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VramReadWritesFixedRamBufferAndPreservesNeighbors(bool shared)
    {
        var cpu = ExecuteProgram($$"""
            byte[] buffer = new byte[6];
            buffer[0] = 99;
            buffer[4] = 77;
            buffer[5] = 88;
            {{(shared ? "State.Buffer = buffer; Read();" : "vram_read(buffer, 4);")}}
            byte first = buffer[0];
            byte last = buffer[3];
            byte neighbor = buffer[4];
            byte tail = buffer[5];
            poke(0x6000, first);
            poke(0x6001, last);
            poke(0x6002, neighbor);
            poke(0x6003, tail);
            test_stop(); while (true) ;
            static extern void test_stop();
            {{(shared ? "static void Read() { vram_read(State.Buffer, 4); }" : "")}}
            static class State { public static byte[] Buffer; }
            """, cpu => cpu.Memory[0x2007] = 0x45);
        Assert.Equal(new byte[] { 0x45, 0x45, 77, 88 }, cpu.Memory[0x6000..0x6004]);
        Assert.Equal(Cpu6502.SoftwareStackTop, cpu.SoftwareStackPointer);
        Assert.Equal(0xFD, cpu.SP);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SetVramUpdateUsesFixedRamAddress(bool shared)
    {
        var cpu = ExecuteProgram($$"""
            byte[] buffer = new byte[22];
            buffer[0] = peek(0x6010);
            {{(shared ? "State.Buffer = buffer; Configure();" : "set_vram_update(buffer);")}}
            test_stop(); while (true) ;
            static extern void test_stop();
            {{(shared ? "static void Configure() { set_vram_update(State.Buffer); }" : "")}}
            static class State { public static byte[] Buffer; }
            """, cpu => cpu.Memory[0x6010] = 0xFF);
        ushort address = (ushort)(cpu.Memory[0x04] | (cpu.Memory[0x05] << 8));
        Assert.InRange(address, NESConstants.LocalStackBase, (ushort)0x07ea);
        Assert.Equal(0xFF, cpu.Memory[address]);
        Assert.Equal(cpu.Memory[0x04] | cpu.Memory[0x05], cpu.Memory[0x06]);
        Assert.Equal(Cpu6502.SoftwareStackTop, cpu.SoftwareStackPointer);
    }
}