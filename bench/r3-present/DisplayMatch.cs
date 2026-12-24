using System.Globalization;

namespace PlayMap.Bench.Present
{
    /// <summary>A display by the rectangle it has on the desktop, in real pixels: x, y, width, height. The number a display has differs
    /// from one list to the next (Windows', DXGI's, GLFW's); its rectangle does not. A rectangle no display has, or that two have, is no
    /// display: the bench flashes white on the one display a person chose and on no other. C# 5 but for its nullable marks, and nothing of
    /// Windows', so that tools/lab-kit/selfcheck.ps1 compiles it by itself.</summary>
    internal static class DisplayMatch
    {
        public const int None = -1;
        public const int Several = -2;

        /// <summary>"X,Y,W,H" as its four numbers, or null: X and Y may be negative, a width and a height are 1 or more.</summary>
        public static int[]? Read(string? words)
        {
            var parts = (words ?? "").Split(',');
            if (parts.Length != 4)
                return null;
            var rectangle = new int[4];
            for (var i = 0; i < 4; i++)
            {
                if (!int.TryParse(parts[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out rectangle[i]))
                    return null;
            }
            return rectangle[2] > 0 && rectangle[3] > 0 ? rectangle : null;
        }

        /// <summary>Which of <paramref name="shown"/> has exactly the rectangle <paramref name="wanted"/>: its place,
        /// <see cref="None"/> or <see cref="Several"/>.</summary>
        public static int Find(int[][] shown, int[] wanted)
        {
            var found = None;
            for (var i = 0; i < shown.Length; i++)
            {
                if (shown[i][0] != wanted[0] || shown[i][1] != wanted[1] || shown[i][2] != wanted[2] || shown[i][3] != wanted[3])
                    continue;
                if (found != None)
                    return Several;
                found = i;
            }
            return found;
        }
    }
}
