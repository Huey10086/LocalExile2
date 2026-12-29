namespace GameServer.Core.World;

/// <summary>Grid cells traversed by the line checks in <see cref="Poe2Pathfinder"/>.</summary>
public static class ClientPathfinder
{
    /// <summary>Enumerates the Bresenham line in travel order, including both endpoints.</summary>
    public static IEnumerable<(int X, int Y)> Line((int X, int Y) a, (int X, int Y) b)
    {
        bool steep = Math.Abs(b.X - a.X) < Math.Abs(b.Y - a.Y);
        int major = steep ? a.Y : a.X, majorEnd = steep ? b.Y : b.X, minor = steep ? a.X : a.Y, minorEnd = steep ? b.X : b.Y;
        int majorLen = Math.Abs(majorEnd - major), minorLen = Math.Abs(minorEnd - minor);
        int majorStep = major < majorEnd ? 1 : -1, minorStep = minor < minorEnd ? 1 : minor == minorEnd ? 0 : -1;
        int err = -(majorLen / 2);
        while (major != majorEnd + majorStep)
        {
            yield return steep ? (minor, major) : (major, minor);
            int e = minorLen + err;
            major += majorStep;
            if (e < 1) err = e;
            else { err = e - majorLen; minor += minorStep; }
        }
    }

    /// <summary>The cells of <see cref="Line"/>, for the searches that ask thousands of lines: nothing is made for them.</summary>
    public static LineOfCells Cells((int X, int Y) a, (int X, int Y) b) => new(a, b);

    public struct LineOfCells
    {
        readonly bool _steep;
        readonly int _end, _majorLen, _minorLen, _majorStep, _minorStep;
        int _major, _minor, _err;

        internal LineOfCells((int X, int Y) a, (int X, int Y) b)
        {
            _steep = Math.Abs(b.X - a.X) < Math.Abs(b.Y - a.Y);
            (_major, int majorEnd, _minor, int minorEnd) = _steep ? (a.Y, b.Y, a.X, b.X) : (a.X, b.X, a.Y, b.Y);
            (_majorLen, _minorLen) = (Math.Abs(majorEnd - _major), Math.Abs(minorEnd - _minor));
            (_majorStep, _minorStep) = (_major < majorEnd ? 1 : -1, _minor < minorEnd ? 1 : _minor == minorEnd ? 0 : -1);
            (_err, _end) = (-(_majorLen / 2), majorEnd + _majorStep);
        }

        public readonly LineOfCells GetEnumerator() => this;
        public (int X, int Y) Current { get; private set; }

        public bool MoveNext()
        {
            if (_major == _end) return false;
            Current = _steep ? (_minor, _major) : (_major, _minor);
            int e = _minorLen + _err;
            _major += _majorStep;
            if (e < 1) _err = e;
            else { _err = e - _majorLen; _minor += _minorStep; }
            return true;
        }
    }
}
