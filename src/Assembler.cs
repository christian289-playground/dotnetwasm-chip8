namespace Chip8;

/// <summary>내장 ROM을 읽을 수 있는 형태로 작성하기 위한 작은 CHIP-8 어셈블러.</summary>
internal sealed class Assembler
{
    private readonly List<byte> bytes = [];
    private readonly Dictionary<string, int> labels = [];
    private readonly List<(int Offset, string Label)> references = [];

    public void Label(string name) => labels.Add(name, Machine.ProgramStart + bytes.Count);

    public void Cls() => Emit(0x00E0);
    public void Ret() => Emit(0x00EE);
    public void Jp(string label) => Reference(0x1000, label);
    public void Call(string label) => Reference(0x2000, label);
    public void Se(int x, int value) => Emit(0x3000 | x << 8 | value);
    public void Sne(int x, int value) => Emit(0x4000 | x << 8 | value);
    public void SeReg(int x, int y) => Emit(0x5000 | x << 8 | y << 4);
    public void Ld(int x, int value) => Emit(0x6000 | x << 8 | value);
    public void Add(int x, int value) => Emit(0x7000 | x << 8 | (value & 0xFF));
    public void LdReg(int x, int y) => Emit(0x8000 | x << 8 | y << 4);
    public void Or(int x, int y) => Emit(0x8001 | x << 8 | y << 4);
    public void And(int x, int y) => Emit(0x8002 | x << 8 | y << 4);
    public void Xor(int x, int y) => Emit(0x8003 | x << 8 | y << 4);
    public void AddReg(int x, int y) => Emit(0x8004 | x << 8 | y << 4);
    public void Sub(int x, int y) => Emit(0x8005 | x << 8 | y << 4);
    public void Shr(int x, int y) => Emit(0x8006 | x << 8 | y << 4);
    public void Subn(int x, int y) => Emit(0x8007 | x << 8 | y << 4);
    public void Shl(int x, int y) => Emit(0x800E | x << 8 | y << 4);
    public void SneReg(int x, int y) => Emit(0x9000 | x << 8 | y << 4);
    public void LdI(string label) => Reference(0xA000, label);
    public void LdI(int address) => Emit(0xA000 | address);
    public void JpV0(string label) => Reference(0xB000, label);
    public void Rnd(int x, int mask) => Emit(0xC000 | x << 8 | mask);
    public void Drw(int x, int y, int rows) => Emit(0xD000 | x << 8 | y << 4 | rows);
    public void Skp(int x) => Emit(0xE09E | x << 8);
    public void Sknp(int x) => Emit(0xE0A1 | x << 8);
    public void LdFromDt(int x) => Emit(0xF007 | x << 8);
    public void LdDt(int x) => Emit(0xF015 | x << 8);
    public void LdSt(int x) => Emit(0xF018 | x << 8);
    public void AddI(int x) => Emit(0xF01E | x << 8);
    public void LdFont(int x) => Emit(0xF029 | x << 8);
    public void Bcd(int x) => Emit(0xF033 | x << 8);
    public void Store(int lastRegister) => Emit(0xF055 | lastRegister << 8);
    public void Load(int lastRegister) => Emit(0xF065 | lastRegister << 8);

    /// <summary>'#'이 켜진 점인 8칸 이하의 그림을 스프라이트 데이터로 넣는다.</summary>
    public void Sprite(string label, params ReadOnlySpan<string> rows)
    {
        Label(label);
        foreach (var row in rows)
        {
            var bits = 0;
            for (var column = 0; column < row.Length; column++)
                if (row[column] == '#') bits |= 0x80 >> column;
            bytes.Add((byte)bits);
        }
    }

    /// <summary>ROM이 작업 공간으로 쓰는 0으로 채운 바이트.</summary>
    public void Reserve(string label, int length)
    {
        Label(label);
        bytes.AddRange(new byte[length]);
    }

    public byte[] Build()
    {
        var rom = bytes.ToArray();
        foreach (var (offset, label) in references)
        {
            var address = labels[label];
            rom[offset] |= (byte)(address >> 8);
            rom[offset + 1] = (byte)address;
        }
        return rom;
    }

    private void Reference(int opcode, string label)
    {
        references.Add((bytes.Count, label));
        Emit(opcode);
    }

    private void Emit(int opcode)
    {
        bytes.Add((byte)(opcode >> 8));
        bytes.Add((byte)opcode);
    }
}
