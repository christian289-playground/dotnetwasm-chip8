namespace Chip8;

/// <summary>이 프로젝트를 위해 직접 만든 내장 ROM.</summary>
internal static class Roms
{
    public static byte[] Get(string id) => id switch
    {
        "starfall" => Starfall(),
        "keypad" => KeypadTest(),
        "opcheck" => OpcodeCheck(),
        "steps" => StepExample(),
        _ => throw new ArgumentException($"알 수 없는 내장 ROM: {id}", nameof(id)),
    };

    /// <summary>
    /// 별비 피하기. 4·6 키로 우주선을 움직여 떨어지는 별 셋을 피한다.
    /// 별은 세로 구역(0–15, 16–31, 32–47)을 하나씩 맡아 서로 겹치지 않고,
    /// 점수판은 오른쪽 48열 밖에 있으므로 DRW의 VF는 우주선과 별의 충돌만 뜻한다.
    /// </summary>
    private static byte[] Starfall()
    {
        const int ShipX = 3, ShipY = 4, Score = 0xB, Lives = 0xC, TickFrames = 0xD, Temp = 0xE, Flag = 0xF;
        ReadOnlySpan<(int X, int Y, int Lane, int StartY)> stars =
            [(5, 6, 0, 10), (7, 8, 16, 0), (9, 0xA, 32, 20)];
        var a = new Assembler();

        // 제목 화면
        a.Cls();
        Word(a, "STAR", 18, 2);
        Word(a, "FALL", 18, 11);
        Stamp(a, "star", 5, 4);
        Stamp(a, "star", 53, 8);
        Stamp(a, "star", 49, 25);
        Stamp(a, "ship", 9, 25);

        // 5 키를 기다리는 동안에도 난수를 계속 뽑아, 누른 순간에 따라 판이 달라진다.
        a.Label("wait");
        a.Rnd(Temp, 0xFF);
        a.LdFromDt(0);
        a.Se(0, 0);
        a.Jp("poll");
        a.Call("prompt");
        a.Ld(0, 30);
        a.LdDt(0);
        a.Label("poll");
        a.Ld(0, 5);
        a.Skp(0);
        a.Jp("wait");
        a.Ld(0, 6);
        a.LdSt(0);

        a.Ld(Score, 0);
        a.Ld(Lives, 3);
        a.Ld(TickFrames, 3);

        // 한 판(목숨 하나) 준비
        a.Label("round");
        a.Cls();
        a.LdI("wall");
        a.Ld(0, 48);
        a.Ld(1, 0);
        a.Drw(0, 1, 15);
        a.Ld(1, 15);
        a.Drw(0, 1, 15);
        a.Ld(1, 30);
        a.Drw(0, 1, 2);
        Stamp(a, "star", 53, 1);
        a.Call("score");
        Stamp(a, "ship", 52, 18);
        a.LdFont(Lives);
        a.Ld(0, 54);
        a.Ld(1, 25);
        a.Drw(0, 1, 5);
        a.Ld(ShipX, 20);
        a.Ld(ShipY, 26);
        a.LdI("ship");
        a.Drw(ShipX, ShipY, 5);
        foreach (var star in stars)
        {
            RandomColumn(a, star.X, star.Lane);
            a.Ld(star.Y, star.StartY);
            a.LdI("star");
            a.Drw(star.X, star.Y, 5);
        }

        // 첫 프레임부터 이동 키를 읽고, 지연 타이머로 한 걸음의 길이를 맞춘다.
        a.Label("tick");
        a.LdDt(TickFrames);
        Move(key: 4, edge: 0, delta: -2, next: "right");
        a.Label("right");
        Move(key: 6, edge: 40, delta: 2, next: "stars");
        a.Label("stars");
        for (var index = 0; index < stars.Length; index++)
        {
            var star = stars[index];
            a.LdI("star");
            a.Drw(star.X, star.Y, 5); // 지우기
            a.Add(star.Y, 1);
            a.Se(star.Y, 30);
            a.Jp($"draw{index}");
            a.Ld(star.Y, 0);
            RandomColumn(a, star.X, star.Lane);
            a.Call("point");
            a.LdI("star");
            a.Label($"draw{index}");
            a.Drw(star.X, star.Y, 5);
            a.Se(Flag, 0);
            a.Jp("hit");
        }
        a.Label("idle");
        a.LdFromDt(0);
        a.Se(0, 0);
        a.Jp("idle");
        a.Jp("tick");

        // 충돌: 우주선이 깜빡이고 목숨이 줄어든다.
        a.Label("hit");
        a.Ld(0, 20);
        a.LdSt(0);
        a.Ld(Temp, 6);
        a.Label("flash");
        a.LdI("ship");
        a.Drw(ShipX, ShipY, 5);
        a.Ld(0, 6);
        a.Call("sleep");
        a.Add(Temp, -1);
        a.Se(Temp, 0);
        a.Jp("flash");
        a.Add(Lives, -1);
        a.Se(Lives, 0);
        a.Jp("round");

        // 게임 오버
        a.Cls();
        Word(a, "GAME", 18, 1);
        Word(a, "OVER", 18, 9);
        DrawScore(a, 25, 17);
        a.Ld(0, 60);
        a.Call("sleep");
        a.Jp("wait");

        // 서브루틴
        a.Label("point");
        a.Sne(Score, 255);
        a.Ret();
        a.Call("score"); // 이전 점수를 XOR로 지우고
        a.Add(Score, 1);
        a.Call("score"); // 새 점수를 그린다.
        a.Ld(0, 2);
        a.LdSt(0);
        a.Sne(Score, 20);
        a.Ld(TickFrames, 2);
        a.Ret();

        a.Label("score");
        DrawScore(a, 50, 8);
        a.Ret();

        a.Label("prompt"); // 깜빡이는 5 키 모양
        a.LdI("keycap");
        a.Ld(0, 28);
        a.Ld(1, 23);
        a.Drw(0, 1, 8);
        a.Ld(2, 5);
        a.LdFont(2);
        a.Add(0, 2);
        a.Add(1, 2);
        a.Drw(0, 1, 5);
        a.Ret();

        a.Label("sleep"); // V0 프레임 동안 쉬기
        a.LdDt(0);
        a.Label("sleeping");
        a.LdFromDt(0);
        a.Se(0, 0);
        a.Jp("sleeping");
        a.Ret();

        a.Sprite("ship",
            "...#",
            "..###",
            ".##.##",
            "#######",
            "#.#.#.#");
        a.Sprite("star",
            "..#",
            "..#",
            "#####",
            ".###",
            ".#.#");
        a.Sprite("wall", [.. Enumerable.Repeat("#", 15)]);
        a.Sprite("keycap",
            "########",
            "#......#",
            "#......#",
            "#......#",
            "#......#",
            "#......#",
            "#......#",
            "########");
        a.Sprite("letter-S", ".####", "##..##", "##", ".####", "....##", "##..##", ".####");
        a.Sprite("letter-T", "######", "..##", "..##", "..##", "..##", "..##", "..##");
        a.Sprite("letter-A", ".####", "##..##", "##..##", "######", "##..##", "##..##", "##..##");
        a.Sprite("letter-R", "#####", "##..##", "##..##", "#####", "##.##", "##..##", "##..##");
        a.Sprite("letter-F", "######", "##", "##", "#####", "##", "##", "##");
        a.Sprite("letter-L", "##", "##", "##", "##", "##", "##", "######");
        a.Sprite("letter-G", ".####", "##..##", "##", "##.###", "##..##", "##..##", ".####");
        a.Sprite("letter-M", "##..##", "######", "######", "##..##", "##..##", "##..##", "##..##");
        a.Sprite("letter-E", "######", "##", "##", "#####", "##", "##", "######");
        a.Sprite("letter-O", ".####", "##..##", "##..##", "##..##", "##..##", "##..##", ".####");
        a.Sprite("letter-V", "##..##", "##..##", "##..##", "##..##", "##..##", ".####", "..##");
        a.Reserve("digits", 3); // 점수의 BCD 작업 공간
        return a.Build();

        void Move(int key, int edge, int delta, string next)
        {
            a.Ld(Temp, key);
            a.Skp(Temp);
            a.Jp(next);
            a.Sne(ShipX, edge);
            a.Jp(next);
            a.LdI("ship");
            a.Drw(ShipX, ShipY, 5);
            a.Add(ShipX, delta);
            a.Drw(ShipX, ShipY, 5);
            a.Se(Flag, 0);
            a.Jp("hit");
        }

        static void RandomColumn(Assembler a, int x, int lane)
        {
            a.Rnd(x, 0x07);
            a.Rnd(0, 0x03);
            a.AddReg(x, 0);
            a.Add(x, lane);
        }

        static void DrawScore(Assembler a, int left, int top)
        {
            a.LdI("digits");
            a.Bcd(Score);
            a.Load(2); // V0..V2 = 백·십·일
            a.LdFont(0);
            a.Ld(Temp, left);
            a.Ld(0, top);
            a.Drw(Temp, 0, 5);
            a.LdFont(1);
            a.Add(Temp, 5);
            a.Drw(Temp, 0, 5);
            a.LdFont(2);
            a.Add(Temp, 5);
            a.Drw(Temp, 0, 5);
        }

        static void Word(Assembler a, string word, int left, int top)
        {
            a.Ld(0, left);
            a.Ld(1, top);
            foreach (var letter in word)
            {
                a.LdI($"letter-{letter}");
                a.Drw(0, 1, 7);
                a.Add(0, 7);
            }
        }

        static void Stamp(Assembler a, string sprite, int left, int top)
        {
            a.Ld(0, left);
            a.Ld(1, top);
            a.LdI(sprite);
            a.Drw(0, 1, 5);
        }
    }

    /// <summary>화면의 4×4 칸이 키패드와 같은 배치이고, 누른 키의 칸이 반전된다.</summary>
    private static byte[] KeypadTest()
    {
        ReadOnlySpan<byte> layout = [1, 2, 3, 0xC, 4, 5, 6, 0xD, 7, 8, 9, 0xE, 0xA, 0, 0xB, 0xF];
        const int Current = 2, Changed = 3, FirstRow = 4, Tone = 8, Key = 0xE, Flag = 0xF;
        var a = new Assembler();

        a.Cls();
        for (var cell = 0; cell < layout.Length; cell++)
        {
            a.Ld(0, 13 + cell % 4 * 10 + 2);
            a.Ld(1, cell / 4 * 8 + 1);
            a.Ld(2, layout[cell]);
            a.LdFont(2);
            a.Drw(0, 1, 5);
        }

        a.LdI("block");
        a.Ld(Tone, 4);
        a.Label("scan");
        for (var row = 0; row < 4; row++)
        {
            // V4~V7에 줄별로 네 키의 상태를 저장한다. 키를 뗄 때까지 기다리지 않는다.
            var previous = FirstRow + row;
            a.Ld(Current, 0);
            for (var col = 0; col < 4; col++)
            {
                a.Ld(Key, layout[row * 4 + col]);
                a.Sknp(Key);
                a.Add(Current, 1 << col);
            }
            a.SneReg(Current, previous);
            a.Jp($"done{row}");
            a.LdReg(Changed, Current);
            a.Xor(Changed, previous);
            a.LdReg(previous, Current);
            a.And(Current, Changed);
            a.Se(Current, 0);
            a.LdSt(Tone); // 새로 누른 키가 있을 때만 소리를 낸다.

            a.Ld(1, row * 8);
            for (var col = 0; col < 4; col++)
            {
                var next = $"next{row}_{col}";
                a.Shr(Changed, Changed); // 바뀐 칸만 한 번씩 XOR로 반전한다.
                a.Sne(Flag, 0);
                a.Jp(next);
                a.Ld(0, 13 + col * 10);
                a.Drw(0, 1, 7);
                a.Label(next);
            }
            a.Label($"done{row}");
        }
        a.Jp("scan");

        a.Sprite("block", [.. Enumerable.Repeat("########", 7)]);
        return a.Build();
    }

    /// <summary>
    /// 주요 명령을 스스로 검사한다. VE는 검사 번호이고, 모두 통과하면 체크 표시와 18(VE = 0x12)을 보여 준다.
    /// 실패하면 X 표시와 실패한 검사 번호가 남는다.
    /// </summary>
    private static byte[] OpcodeCheck()
    {
        const int Number = 0xE, Flag = 0xF;
        var a = new Assembler();
        var count = 0;

        Begin(); // LD, SE, SNE
        a.Ld(0, 0x2A);
        Expect(0, 0x2A);
        a.Sne(0, 0);
        a.Jp("fail");

        Begin(); // 7XNN은 넘치면 감기고 VF를 건드리지 않는다.
        a.Ld(Flag, 7);
        a.Ld(0, 0xFF);
        a.Add(0, 2);
        Expect(0, 1);
        Expect(Flag, 7);

        Begin(); // 5XY0, 9XY0
        a.Ld(1, 5);
        a.Ld(2, 5);
        a.SeReg(1, 2);
        a.Jp("fail");
        a.Ld(2, 6);
        a.SneReg(1, 2);
        a.Jp("fail");

        Begin(); // OR, AND, XOR
        a.Ld(1, 0x0A);
        a.Ld(0, 0x0C);
        a.Ld(Flag, 1);
        a.Or(0, 1);
        Expect(Flag, 0);
        Expect(0, 0x0E);
        a.Ld(0, 0x0C);
        a.And(0, 1);
        Expect(0, 0x08);
        a.Ld(0, 0x0C);
        a.Xor(0, 1);
        Expect(0, 0x06);

        Begin(); // ADD와 올림
        a.Ld(0, 200);
        a.Ld(1, 100);
        a.AddReg(0, 1);
        Expect(Flag, 1);
        Expect(0, 44);
        a.AddReg(0, 1);
        Expect(Flag, 0);
        Expect(0, 144);

        Begin(); // SUB와 빌림
        a.Ld(0, 5);
        a.Ld(1, 10);
        a.Sub(0, 1);
        Expect(Flag, 0);
        Expect(0, 251);
        a.Ld(0, 10);
        a.Ld(1, 5);
        a.Sub(0, 1);
        Expect(Flag, 1);
        Expect(0, 5);

        Begin(); // SUBN
        a.Ld(0, 5);
        a.Ld(1, 12);
        a.Subn(0, 1);
        Expect(Flag, 1);
        Expect(0, 7);

        Begin(); // SHR, SHL은 VY를 민다.
        a.Ld(1, 0x81);
        a.Shr(0, 1);
        Expect(Flag, 1);
        Expect(0, 0x40);
        a.Shl(0, 1);
        Expect(Flag, 1);
        Expect(0, 0x02);

        Begin(); // 중첩 CALL, RET
        a.Call("outer");
        Expect(0, 9);

        Begin(); // BNNN: table + V0(4)가 검사 다음 줄이다.
        a.Ld(0, 4);
        a.JpV0("table");
        a.Label("table");
        a.Jp("fail");
        a.Jp("fail");

        Begin(); // FX33, FX65
        a.Ld(0, 234);
        a.LdI("scratch");
        a.Bcd(0);
        a.Load(2);
        Expect(0, 2);
        Expect(1, 3);
        Expect(2, 4);

        Begin(); // FX55, FX65는 I를 증가시킨다.
        a.Ld(0, 11);
        a.Ld(1, 22);
        a.LdI("scratch");
        a.Store(1);
        a.Ld(0, 33);
        a.Store(0);
        a.LdI("scratch");
        a.Load(2);
        Expect(0, 11);
        Expect(1, 22);
        Expect(2, 33);

        Begin(); // FX1E
        a.LdI("scratch");
        a.Ld(3, 2);
        a.AddI(3);
        a.Load(0);
        Expect(0, 33);

        Begin(); // FX29: 글꼴 1의 첫 줄
        a.Ld(0, 1);
        a.LdFont(0);
        a.Load(0);
        Expect(0, 0x20);

        Begin(); // DXYN 충돌, 00E0
        a.Cls();
        a.Ld(0, 0);
        a.LdFont(0);
        a.Drw(0, 0, 5);
        Expect(Flag, 0);
        a.Drw(0, 0, 5);
        Expect(Flag, 1);
        a.Drw(0, 0, 5);
        a.Cls();
        a.Drw(0, 0, 5);
        Expect(Flag, 0);

        Begin(); // CXNN 마스크
        a.Rnd(0, 0);
        Expect(0, 0);

        Begin(); // EXA1: 0 키를 누르지 않은 상태
        a.Ld(0, 0);
        a.Sknp(0);
        a.Jp("fail");

        Begin(); // FX15, FX07: 타이머가 0까지 줄어든다.
        a.Ld(0, 3);
        a.LdDt(0);
        a.LdFromDt(1);
        a.Sne(1, 0);
        a.Jp("fail");
        a.Label("delay");
        a.LdFromDt(1);
        a.Se(1, 0);
        a.Jp("delay");

        a.LdI("check");
        a.Jp("report");
        a.Label("fail");
        a.LdI("cross");
        a.Label("report");
        a.Cls();
        a.Ld(0, 20);
        a.Ld(1, 13);
        a.Drw(0, 1, 6);
        a.LdI("scratch");
        a.Bcd(Number);
        a.Load(2);
        a.Ld(3, 34);
        a.Ld(4, 13);
        a.LdFont(1);
        a.Drw(3, 4, 5);
        a.Add(3, 5);
        a.LdFont(2);
        a.Drw(3, 4, 5);
        a.Label("done");
        a.Jp("done");

        a.Label("outer");
        a.Call("inner");
        a.Add(0, 4);
        a.Ret();
        a.Label("inner");
        a.Ld(0, 5);
        a.Ret();

        a.Sprite("check",
            ".......#",
            "......##",
            ".....##",
            "##..##",
            ".####",
            "..##");
        a.Sprite("cross",
            "##...##",
            ".##.##",
            "..###",
            "..###",
            ".##.##",
            "##...##");
        a.Reserve("scratch", 3);
        return a.Build();

        void Begin() => a.Ld(Number, ++count);

        void Expect(int register, int value)
        {
            a.Se(register, value);
            a.Jp("fail");
        }
    }

    /// <summary>25 + 7을 계산해 화면에 32를 그린다. 한 명령씩 따라가기 위한 짧은 예제.</summary>
    private static byte[] StepExample()
    {
        var a = new Assembler();
        a.Ld(0, 25);          // 200
        a.Ld(1, 7);           // 202
        a.AddReg(0, 1);       // 204: V0 = 0x20
        a.Sub(1, 0);          // 206: V1 = 7 - 32 = 0xE7, VF = 0
        a.LdI(0x300);         // 208
        a.Bcd(0);             // 20A: 0, 3, 2
        a.Load(2);            // 20C
        a.Ld(0xA, 26);        // 20E
        a.Ld(0xB, 13);        // 210
        a.LdFont(1);          // 212
        a.Drw(0xA, 0xB, 5);   // 214: "3"
        a.Add(0xA, 6);        // 216
        a.LdFont(2);          // 218
        a.Drw(0xA, 0xB, 5);   // 21A: "2"
        a.Label("end");
        a.Jp("end");          // 21C
        return a.Build();
    }
}
