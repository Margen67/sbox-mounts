namespace RuneScape;

internal static class Palette
{
	internal static byte Channel( int hsl, double offset )
	{
		double h = ((hsl >> 10) + 0.5) / 64 + offset;
		h -= Math.Floor( h );
		double s = ((hsl >> 7 & 7) + 0.5) / 8;
		double l = (hsl & 127) / 128.0;
		double amplitude = s * Math.Min( l, 1 - l );
		double weight = Math.Clamp( Math.Min( 6 * h, 4 - 6 * h ), 0, 1 );
		return (byte)Math.Round( (l + amplitude * (2 * weight - 1)) * 255 );
	}
}
