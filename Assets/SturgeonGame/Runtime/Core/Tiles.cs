using System.Collections.Generic;

namespace SturgeonGame.Core
{
    /// <summary>블록 종류. 지나갈 수 있는지는 종류가 아니라 글자로 정한다(생성기와 같은 규칙).</summary>
    public enum TileKind
    {
        Air,
        Ground,
        Brick,
        Item,
        Pipe,
        Enemy,
        Coin,
        Start,
        Goal,
        Solid,   // 그 밖의 막힌 칸
    }

    /// <summary>타일 글자 규칙. ai_sturgeon의 sturgeon_core/common.py와 같다.</summary>
    public static class Tiles
    {
        public const char Empty = '-';
        public const char Ground = 'X';
        public const char Enemy = 'E';
        public const char Coin = 'o';
        public const char Start = '{';
        public const char Goal = '}';

        /// <summary>생성기 도달성 제약의 "열린 칸": OPEN_TEXTS('-Eo') + 시작 + 끝. 나머지 글자는 모두 막힌 칸이다.</summary>
        public const string OpenTexts = "-Eo{}";

        public static bool IsOpenText(char text) => OpenTexts.IndexOf(text) >= 0;

        static readonly Dictionary<char, TileKind> Defaults = new Dictionary<char, TileKind>
        {
            ['-'] = TileKind.Air,
            ['X'] = TileKind.Ground,
            ['S'] = TileKind.Brick,
            ['Q'] = TileKind.Item,
            ['?'] = TileKind.Item,
            ['<'] = TileKind.Pipe,
            ['>'] = TileKind.Pipe,
            ['['] = TileKind.Pipe,
            [']'] = TileKind.Pipe,
            ['E'] = TileKind.Enemy,
            ['o'] = TileKind.Coin,
            ['{'] = TileKind.Start,
            ['}'] = TileKind.Goal,
        };

        public static TileKind DefaultKind(char text) =>
            Defaults.TryGetValue(text, out var kind) ? kind : TileKind.Solid;

        /// <summary>JSON legend의 이름을 종류로 바꾼다. 모르는 이름이면 false.</summary>
        public static bool TryParseKind(string name, out TileKind kind)
        {
            switch ((name ?? "").Trim().ToLowerInvariant())
            {
                case "air": case "empty": case "sky": kind = TileKind.Air; return true;
                case "ground": kind = TileKind.Ground; return true;
                case "solid": case "block": kind = TileKind.Solid; return true;
                case "brick": kind = TileKind.Brick; return true;
                case "item": case "question": kind = TileKind.Item; return true;
                case "pipe": kind = TileKind.Pipe; return true;
                case "enemy": kind = TileKind.Enemy; return true;
                case "coin": kind = TileKind.Coin; return true;
                case "start": kind = TileKind.Start; return true;
                case "goal": case "end": kind = TileKind.Goal; return true;
                default: kind = TileKind.Solid; return false;
            }
        }
    }
}
