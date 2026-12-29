using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;

namespace Chip8;

/// <summary>main.js가 호출하는 경계.</summary>
public static partial class Emulator
{
    // RunFrame·Step이 돌려주는 비트
    private const int Beeping = 1, Halted = 2;

    private static readonly Machine Vm = new();
    private static readonly byte[] Glow = new byte[Machine.Width * Machine.Height];
    private static readonly uint[] Pixels = GC.AllocateArray<uint>(Machine.Width * Machine.Height, pinned: true);
    private static readonly uint[] Shades = BuildShades();
    private static readonly int[] Snapshot = new int[6 + 16 + 16];

    [JSExport]
    public static void LoadSample(string id)
    {
        Vm.Load(Roms.Get(id));
        Array.Clear(Glow);
    }

    /// <returns>성공하면 빈 문자열, 아니면 거절한 이유.</returns>
    [JSExport]
    public static string LoadRom([JSMarshalAs<JSType.Array<JSType.Number>>] byte[] rom)
    {
        var error = Vm.Load(rom);
        if (error is null) Array.Clear(Glow);
        return error ?? "";
    }

    /// <summary>브라우저에서 실제로 실행 중인 런타임의 이름과 버전.</summary>
    [JSExport]
    public static string Runtime() => RuntimeInformation.FrameworkDescription;

    [JSExport]
    public static int MaxRomSize() => Machine.MaxRomSize;

    [JSExport]
    public static void Reset()
    {
        Vm.Reset();
        Array.Clear(Glow);
    }

    [JSExport]
    public static int RunFrame(int cyclesPerFrame)
    {
        Vm.RunFrame(cyclesPerFrame);
        return Flags();
    }

    [JSExport]
    public static int Step(int cyclesPerFrame)
    {
        Vm.Cycle(cyclesPerFrame);
        return Flags();
    }

    [JSExport]
    public static void SetKey(int key, bool down) => Vm.SetKey(key, down);

    [JSExport]
    public static string Trap() => Vm.Trap ?? "";

    /// <summary>화면을 RGBA 버퍼에 그리고 주소를 돌려준다.</summary>
    /// <param name="persist">꺼진 점을 잔상처럼 서서히 지워 XOR 깜빡임을 줄인다. 멈춘 화면은 false.</param>
    [JSExport]
    public static int Draw(bool persist)
    {
        var screen = Vm.Screen;
        for (var y = 0; y < Machine.Height; y++)
        {
            var row = screen[y];
            for (var x = 0; x < Machine.Width; x++)
            {
                var index = y * Machine.Width + x;
                var lit = (row >> (Machine.Width - 1 - x) & 1) != 0;
                Glow[index] = lit ? (byte)255 : persist ? (byte)(Glow[index] * 5 / 8) : (byte)0;
                Pixels[index] = Shades[Glow[index]];
            }
        }
        return (int)Marshal.UnsafeAddrOfPinnedArrayElement(Pixels, 0);
    }

    /// <summary>[PC, I, SP, DT, ST, 실행 명령 수, V0..VF, 스택 16칸]</summary>
    [JSExport]
    [return: JSMarshalAs<JSType.Array<JSType.Number>>]
    public static int[] State()
    {
        Snapshot[0] = Vm.Pc;
        Snapshot[1] = Vm.I;
        Snapshot[2] = Vm.Sp;
        Snapshot[3] = Vm.DelayTimer;
        Snapshot[4] = Vm.SoundTimer;
        Snapshot[5] = Vm.Cycles;
        for (var i = 0; i < 16; i++)
        {
            Snapshot[6 + i] = Vm.Registers[i];
            Snapshot[22 + i] = Vm.Stack[i];
        }
        return Snapshot;
    }

    /// <summary>직전·현재·이어지는 명령을 [종류, 주소, 코드, 표기, 설명] 다섯 칸씩 돌려준다.</summary>
    [JSExport]
    [return: JSMarshalAs<JSType.Array<JSType.String>>]
    public static string[] Listing()
    {
        var rows = new List<string>(7 * 5);
        if (Vm.LastPc >= 0 && Vm.LastPc != Vm.Pc) Append("last", Vm.LastPc);
        for (var i = 0; i < 6; i++)
        {
            var address = Vm.Pc + i * 2;
            if (address > Machine.MemorySize - 2) break;
            Append(i == 0 ? "now" : "next", address);
        }
        return [.. rows];

        void Append(string kind, int address)
        {
            var op = Vm.ReadWord(address);
            var (mnemonic, meaning) = Disassembler.Describe(address, op);
            rows.AddRange([kind, $"{address:X3}", $"{op:X4}", mnemonic, meaning]);
        }
    }

    private static int Flags() => (Vm.SoundedLastFrame ? Beeping : 0) | (Vm.Trap is null ? 0 : Halted);

    // 꺼진 색(#12101c)에서 켜진 색(#d6c8ff)까지. ImageData의 바이트 순서(RGBA)로 채운다.
    private static uint[] BuildShades()
    {
        var shades = new uint[256];
        for (var level = 0; level < shades.Length; level++)
        {
            uint Mix(int off, int on) => (uint)(off + (on - off) * level / 255);
            shades[level] = 0xFF000000 | Mix(0x1C, 0xFF) << 16 | Mix(0x10, 0xC8) << 8 | Mix(0x12, 0xD6);
        }
        return shades;
    }
}
