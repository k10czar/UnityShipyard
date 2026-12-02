namespace K10.Shipyard
{
    /// <summary>Console and window colors, so the tool needs no other library.</summary>
    public static class ShipText
    {
        public const string NAME = "#F0E68C";
        public const string NUMBER = "#87CEFA";
        public const string GOOD = "#7CDB7C";
        public const string WARN = "#FFC04D";
        public const string BAD = "#FF7A6B";
        public const string GRAY = "#9A9A9A";

        public static string Paint( this string text, string color ) => $"<color={color}>{text}</color>";
    }
}
