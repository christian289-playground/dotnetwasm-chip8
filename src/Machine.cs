namespace Chip8;

/// <summary>
/// COSMAC VIP 규칙을 따르는 CHIP-8 인터프리터.
/// 시간은 실행한 명령 수로만 흐르고 난수 씨앗도 고정이라, 같은 ROM과 같은 입력이면 결과가 항상 같다.
/// </summary>
internal sealed class Machine
{
    public const int Width = 64;
    public const int Height = 32;
    public const int MemorySize = 4096;
    public const int ProgramStart = 0x200;
    public const int MaxRomSize = MemorySize - ProgramStart;
    private const int FontStart = 0x050;
    private const int StackDepth = 16;
    // 짧게 두드린 키도 ROM이 읽을 수 있도록 최소 이만큼(60Hz 프레임)은 눌린 것으로 본다.
    private const int MinimumHoldFrames = 6;

    private static ReadOnlySpan<byte> Font =>
    [
        0xF0, 0x90, 0x90, 0x90, 0xF0, // 0
        0x20, 0x60, 0x20, 0x20, 0x70, // 1
        0xF0, 0x10, 0xF0, 0x80, 0xF0, // 2
        0xF0, 0x10, 0xF0, 0x10, 0xF0, // 3
        0x90, 0x90, 0xF0, 0x10, 0x10, // 4
        0xF0, 0x80, 0xF0, 0x10, 0xF0, // 5
        0xF0, 0x80, 0xF0, 0x90, 0xF0, // 6
        0xF0, 0x10, 0x20, 0x40, 0x40, // 7
        0xF0, 0x90, 0xF0, 0x90, 0xF0, // 8
        0xF0, 0x90, 0xF0, 0x10, 0xF0, // 9
        0xF0, 0x90, 0xF0, 0x90, 0x90, // A
        0xE0, 0x90, 0xE0, 0x90, 0xE0, // B
        0xF0, 0x80, 0x80, 0x80, 0xF0, // C
        0xE0, 0x90, 0x90, 0x90, 0xE0, // D
        0xF0, 0x80, 0xF0, 0x80, 0xF0, // E
        0xF0, 0x80, 0xF0, 0x80, 0x80, // F
    ];

    private readonly byte[] memory = new byte[MemorySize];
    private readonly ulong[] screen = new ulong[Height]; // 최상위 비트가 x = 0
    private readonly byte[] registers = new byte[16];
    private readonly ushort[] stack = new ushort[StackDepth];
    private readonly bool[] held = new bool[16];
    private readonly int[] holdFrames = new int[16];
    private byte[] rom = [];
    private int keyAwaitingRelease = -1;
    private int frameCycle;
    private uint random;

    public int Pc { get; private set; }
    /// <summary>직전에 실행한 명령의 주소. 아직 없으면 -1.</summary>
    public int LastPc { get; private set; }
    public int I { get; private set; }
    public int Sp { get; private set; }
    public byte DelayTimer { get; private set; }
    public byte SoundTimer { get; private set; }
    /// <summary>마지막으로 끝난 프레임에서 소리 타이머가 켜져 있었는지 여부.</summary>
    public bool SoundedLastFrame { get; private set; }
    public int Cycles { get; private set; }
    public string? Trap { get; private set; }
    public ReadOnlySpan<byte> Registers => registers;
    public ReadOnlySpan<ushort> Stack => stack;
    public ReadOnlySpan<ulong> Screen => screen;

    public Machine() => Reset();

    /// <summary>ROM을 올리고 처음 상태로 만든다. 실패하면 이유를 돌려주고 기존 상태는 그대로 둔다.</summary>
    public string? Load(ReadOnlySpan<byte> program)
    {
        if (program.IsEmpty) return "빈 파일입니다.";
        if (program.Length > MaxRomSize) return $"ROM이 너무 큽니다. 최대 {MaxRomSize}바이트까지 읽을 수 있습니다.";
        rom = program.ToArray();
        Reset();
        return null;
    }

    public void Reset()
    {
        Array.Clear(memory);
        Font.CopyTo(memory.AsSpan(FontStart));
        rom.CopyTo(memory, ProgramStart);
        Array.Clear(screen);
        Array.Clear(registers);
        Array.Clear(stack);
        Array.Clear(holdFrames);
        Pc = ProgramStart;
        LastPc = -1;
        I = Sp = Cycles = frameCycle = 0;
        DelayTimer = SoundTimer = 0;
        SoundedLastFrame = false;
        keyAwaitingRelease = -1;
        Trap = null;
        random = 0x9E3779B9;
    }

    public void SetKey(int key, bool down)
    {
        held[key] = down;
        if (down) holdFrames[key] = MinimumHoldFrames;
    }

    public int ReadWord(int address) => memory[address] << 8 | memory[address + 1];

    /// <summary>명령 하나를 실행한다. <paramref name="cyclesPerFrame"/>번마다 60Hz 타이머가 한 칸 줄어든다.</summary>
    public void Cycle(int cyclesPerFrame)
    {
        if (Trap is not null) return;
        Execute();
        if (++frameCycle >= cyclesPerFrame) EndFrame();
    }

    /// <summary>지금 프레임의 남은 명령을 모두 실행한다.</summary>
    public void RunFrame(int cyclesPerFrame)
    {
        do Cycle(cyclesPerFrame);
        while (frameCycle != 0 && Trap is null);
    }

    private void EndFrame()
    {
        frameCycle = 0;
        SoundedLastFrame = SoundTimer > 0;
        if (DelayTimer > 0) DelayTimer--;
        if (SoundTimer > 0) SoundTimer--;
        for (var key = 0; key < holdFrames.Length; key++)
            if (holdFrames[key] > 0) holdFrames[key]--;
    }

    private bool IsDown(int key) => held[key] || holdFrames[key] > 0;

    private void Execute()
    {
        if (Pc > MemorySize - 2)
        {
            Halt("프로그램 카운터가 메모리 끝을 벗어났습니다.");
            return;
        }

        var op = ReadWord(Pc);
        var x = op >> 8 & 0xF;
        var nn = op & 0xFF;
        var nnn = op & 0xFFF;
        var vy = registers[op >> 4 & 0xF];
        ref var vx = ref registers[x];
        var next = Pc + 2;

        switch (op >> 12)
        {
            case 0x0 when op == 0x00E0:
                Array.Clear(screen);
                break;
            case 0x0 when op == 0x00EE:
                if (Sp == 0) { Halt("호출한 곳이 없는데 RET(00EE)을 실행했습니다."); return; }
                next = stack[--Sp];
                break;
            case 0x1:
                next = nnn;
                break;
            case 0x2:
                if (Sp == StackDepth) { Halt($"서브루틴을 {StackDepth}단계보다 깊게 호출했습니다."); return; }
                stack[Sp++] = (ushort)next;
                next = nnn;
                break;
            case 0x3:
                if (vx == nn) next += 2;
                break;
            case 0x4:
                if (vx != nn) next += 2;
                break;
            case 0x5 when (op & 0xF) == 0:
                if (vx == vy) next += 2;
                break;
            case 0x6:
                vx = (byte)nn;
                break;
            case 0x7:
                vx = (byte)(vx + nn);
                break;
            case 0x8 when (op & 0xF) == 0:
                vx = vy;
                break;
            case 0x8:
                (int Value, int Flag)? outcome = (op & 0xF) switch
                {
                    // 원본 동작: 논리 연산은 VF를 0으로, 시프트는 VY를 밀어서 VX에 넣는다.
                    0x1 => (vx | vy, 0),
                    0x2 => (vx & vy, 0),
                    0x3 => (vx ^ vy, 0),
                    0x4 => (vx + vy, vx + vy > 0xFF ? 1 : 0),
                    0x5 => (vx - vy, vx >= vy ? 1 : 0),
                    0x6 => (vy >> 1, vy & 1),
                    0x7 => (vy - vx, vy >= vx ? 1 : 0),
                    0xE => (vy << 1, vy >> 7),
                    _ => null,
                };
                if (outcome is not { } result) { Unknown(op); return; }
                vx = (byte)result.Value;
                registers[0xF] = (byte)result.Flag; // VX가 VF여도 플래그가 남는다.
                break;
            case 0x9 when (op & 0xF) == 0:
                if (vx != vy) next += 2;
                break;
            case 0xA:
                I = nnn;
                break;
            case 0xB:
                next = nnn + registers[0];
                break;
            case 0xC:
                vx = (byte)(NextRandom() & nn);
                break;
            case 0xD:
                if (!Fits(op & 0xF)) return;
                DrawSprite(vx, vy, op & 0xF);
                break;
            case 0xE when nn == 0x9E:
                if (IsDown(vx & 0xF)) next += 2;
                break;
            case 0xE when nn == 0xA1:
                if (!IsDown(vx & 0xF)) next += 2;
                break;
            case 0xF:
                switch (nn)
                {
                    case 0x07:
                        vx = DelayTimer;
                        break;
                    case 0x0A:
                        if (!TryReadKey(ref vx)) next = Pc; // 키가 올 때까지 같은 명령을 반복
                        break;
                    case 0x15:
                        DelayTimer = vx;
                        break;
                    case 0x18:
                        SoundTimer = vx;
                        break;
                    case 0x1E:
                        I = (I + vx) & 0xFFFF;
                        break;
                    case 0x29:
                        I = FontStart + (vx & 0xF) * 5;
                        break;
                    case 0x33:
                        if (!Fits(3)) return;
                        memory[I] = (byte)(vx / 100);
                        memory[I + 1] = (byte)(vx / 10 % 10);
                        memory[I + 2] = (byte)(vx % 10);
                        break;
                    case 0x55:
                        if (!Fits(x + 1)) return;
                        registers.AsSpan(0, x + 1).CopyTo(memory.AsSpan(I));
                        I += x + 1;
                        break;
                    case 0x65:
                        if (!Fits(x + 1)) return;
                        memory.AsSpan(I, x + 1).CopyTo(registers);
                        I += x + 1;
                        break;
                    default:
                        Unknown(op);
                        return;
                }
                break;
            default:
                Unknown(op);
                return;
        }

        LastPc = Pc;
        Pc = next;
        Cycles++;
    }

    /// <summary>I부터 <paramref name="length"/>바이트가 메모리 안에 있는지 확인하고, 아니면 멈춘다.</summary>
    private bool Fits(int length)
    {
        if (I + length <= MemorySize) return true;
        Halt($"I(0x{I:X3})가 가리키는 곳이 4KB 메모리를 벗어났습니다.");
        return false;
    }

    private void DrawSprite(int left, int top, int rows)
    {
        left %= Width;
        top %= Height;
        var collided = false;
        // 시작 좌표는 화면 안으로 감기고, 넘치는 부분은 잘린다.
        for (var row = 0; row < rows && top + row < Height; row++)
        {
            var bits = (ulong)memory[I + row] << 56 >> left;
            collided |= (screen[top + row] & bits) != 0;
            screen[top + row] ^= bits;
        }
        registers[0xF] = collided ? (byte)1 : (byte)0;
    }

    // 원본처럼 키를 눌렀다가 뗀 순간에 값을 받는다.
    private bool TryReadKey(ref byte target)
    {
        if (keyAwaitingRelease < 0)
        {
            for (var key = 0; key < held.Length; key++)
            {
                if (!IsDown(key)) continue;
                keyAwaitingRelease = key;
                break;
            }
            return false;
        }
        if (IsDown(keyAwaitingRelease)) return false;
        target = (byte)keyAwaitingRelease;
        keyAwaitingRelease = -1;
        return true;
    }

    private byte NextRandom()
    {
        random ^= random << 13;
        random ^= random >> 17;
        random ^= random << 5;
        return (byte)(random >> 24);
    }

    private void Unknown(int op) => Halt(op == 0
        ? "빈 메모리(0000)를 실행하려 했습니다. ROM이 끝까지 흘러갔거나 CHIP-8 파일이 아닙니다."
        : $"지원하지 않는 명령 {op:X4}입니다. 클래식 CHIP-8 ROM인지 확인하세요.");

    private void Halt(string reason)
    {
        Trap = $"{Pc:X3}번지: {reason}";
        SoundTimer = 0;
        SoundedLastFrame = false;
    }
}
