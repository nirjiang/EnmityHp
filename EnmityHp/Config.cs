using Dalamud.Configuration;
using System;
using System.Numerics;

namespace EnmityHp
{
    [Serializable]
    class Config : IPluginConfiguration
    {
        public const int DefaultNameGap = 3;
        public const int MaxNameGap = 20;

        public int Version { get; set; } = 1;

        public int DecimalPlaces = 0;
        public Vector4? Color = null;
        public int HpFont = 0;
        public int HpFontSize = 0;
        public int NameGap = DefaultNameGap;
    }
}
