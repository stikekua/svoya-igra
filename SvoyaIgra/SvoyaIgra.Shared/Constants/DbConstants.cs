namespace SvoyaIgra.Shared.Constants
{
    public static class DbConstants
    {
        public const int StringLength = 50;
        public const int LongStringLength = 255;
        public const int LongLongStringLength = 1000;

        public const int ShortStringLength = 20;

        public const int GuidLength = 36;
        public const int HashLength = 64; // SHA-256 in hexadecimal
        public const int ColorLength = 9; // "#RRGGBB" or "#AARRGGBB"
        public const int LangCodeLength = 2;

        public const string SchemaQBank = "QBank";
        public const string SchemaGame = "Game";

    }
}