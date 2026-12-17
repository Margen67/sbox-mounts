using System;

namespace Nu2;

internal sealed partial class SceneData
{
	internal static byte[] Downsample( byte[] source, int w, int h, bool color )
	{
		int nw = Math.Max( 1, w / 2 ), nh = Math.Max( 1, h / 2 );
		var output = new byte[nw * nh * 4];
		for ( int y = 0; y < nh; y++ )
		for ( int x = 0; x < nw; x++ )
		{
			int r = 0, g = 0, b = 0, a = 0, weight = 0, count = 0;
			// Box filter, including the last row/column of odd dimensions.
			// Weight diffuse RGB by coverage, but keep packed surface data independent.
			for ( int v = y * h / nh; v < (y + 1) * h / nh; v++ )
			for ( int u = x * w / nw; u < (x + 1) * w / nw; u++ )
			{
				int p = (v * w + u) * 4;
				int k = color ? source[p + 3] : 1;
				r += source[p] * k;
				g += source[p + 1] * k;
				b += source[p + 2] * k;
				a += source[p + 3];
				weight += k;
				count++;
			}
			int j = (y * nw + x) * 4;
			weight = Math.Max( weight, 1 );
			output[j] = (byte)((r + weight / 2) / weight);
			output[j + 1] = (byte)((g + weight / 2) / weight);
			output[j + 2] = (byte)((b + weight / 2) / weight);
			output[j + 3] = (byte)((a + count / 2) / count);
		}
		return output;
	}

	internal int Levels( int id ) => (uint)id < Textures.Count && Textures[id].Size >= 128
		? Math.Clamp( Int( Textures[id].Offset + 28 ), 1, 13 ) : 0;

	internal byte[] Pixels( int id, out int width, out int height, int level = 0 )
	{
		width = height = 0;
		if ( (uint)id >= Textures.Count ) return null;
		var (p, size) = Textures[id];
		if ( size < 128 || (Int( p + 112 ) & 0xfe00) != 0 ) return null;
		int type = Int( p + 84 );
		if ( type is not (0x31545844 or 0x33545844 or 0x35545844) ) return null;
		int w = Int( p + 16 ), h = Int( p + 12 );
		int step = type == 0x31545844 ? 8 : 16;
		if ( w is < 1 or > 4096 || h is < 1 or > 4096 || ((w + 3) / 4) * ((h + 3) / 4) * step > size - 128 ) return null;
		for ( int l = 0; l < Math.Min( level, Levels( id ) - 1 ); l++ )
		{
			int len = ((w + 3) / 4) * ((h + 3) / 4) * step;
			p += len;
			size -= len;
			w = Math.Max( 1, w / 2 );
			h = Math.Max( 1, h / 2 );
		}
		if ( ((w + 3) / 4) * ((h + 3) / 4) * step > size - 128 ) return null;
		width = w;
		height = h;
		byte[] rgba = new byte[w * h * 4];
		int[] alpha = new int[8];
		p += 128;
		for ( int y = 0; y < h; y += 4 )
		for ( int x = 0; x < w; x += 4, p += step )
		{
			int c = p + step - 8;
			int a = Short( c ), b = Short( c + 2 ), indices = Int( c + 4 );
			bool half = step == 8 && a <= b;
			ulong bits = step == 8 ? 0 : BitConverter.ToUInt64( Data, p );
			if ( type == 0x35545844 )
			{
				alpha[0] = Data[p];
				alpha[1] = Data[p + 1];
				int n = alpha[0] > alpha[1] ? 7 : 5;
				alpha[6] = 0;
				alpha[7] = 255;
				for ( int i = 1; i < n; i++ ) alpha[i + 1] = ((n - i) * alpha[0] + i * alpha[1]) / n;
				bits >>= 16;
			}
			for ( int i = 0; i < 16; i++ )
			{
				int u = x + (i & 3), v = y + (i >> 2);
				if ( u >= w || v >= h ) continue;
				int j = (v * w + u) * 4;
				int k = (indices >> (2 * i)) & 3;
				byte Channel( int shift, int mask )
				{
					int f = ((a >> shift) & mask) * 255 / mask, g = ((b >> shift) & mask) * 255 / mask;
					return (byte)(k switch { 0 => f, 1 => g, 2 => half ? (f + g) / 2 : (2 * f + g) / 3, _ => half ? 0 : (f + 2 * g) / 3 });
				}
				rgba[j] = Channel( 11, 31 );
				rgba[j + 1] = Channel( 5, 63 );
				rgba[j + 2] = Channel( 0, 31 );
				rgba[j + 3] = (byte)(type switch
				{
					0x33545844 => (int)((bits >> (4 * i)) & 15) * 17,
					0x35545844 => alpha[(bits >> (3 * i)) & 7],
					_ => half && k == 3 ? 0 : 255
				});
			}
		}
		return rgba;
	}

	static int Gloss( byte[] pixels, int w, int h, int pixel, int width, int height )
	{
		int Sum( int x, int y )
		{
			int p = (y * w + x) * 4;
			return pixels[p] + pixels[p + 1] + pixels[p + 2];
		}
		if ( w == width && h == height ) return Sum( pixel % width, pixel / width );
		float u = Math.Clamp( (pixel % width + 0.5f) * w / width - 0.5f, 0, w - 1 );
		float v = Math.Clamp( (pixel / width + 0.5f) * h / height - 0.5f, 0, h - 1 );
		int x = (int)u, y = (int)v, x1 = Math.Min( x + 1, w - 1 ), y1 = Math.Min( y + 1, h - 1 );
		float Row( int row ) => Sum( x, row ) * (1 - (u - x)) + Sum( x1, row ) * (u - x);
		return (int)MathF.Round( Row( y ) * (1 - (v - y)) + Row( y1 ) * (v - y) );
	}

	internal byte[] Surface( int normal, int specular, out int width, out int height, int level = 0 )
	{
		var map = Pixels( normal, out width, out height, level );
		var gloss = Pixels( specular, out int sw, out int sh, level );
		bool flat = map == null;
		if ( flat )
		{
			if ( gloss == null ) return null;
			width = sw;
			height = sh;
			map = new byte[sw * sh * 4];
		}
		for ( int j = 0; j < map.Length; j += 4 )
		{
			// Inverse of Standard's hemi-octahedral tangent-space decode.
			float x = flat ? 0 : map[j] - 127.5f, y = flat ? 0 : map[j + 1] - 127.5f;
			float z = flat ? 127 : Math.Max( 1f, map[j + 2] - 127.5f );
			float scale = 127f / (Math.Abs( x ) + Math.Abs( y ) + z);
			map[j] = (byte)MathF.Round( 128 + (x + y) * scale );
			map[j + 1] = (byte)MathF.Round( 128 + (x - y) * scale );
			int roughness = gloss == null ? 184 : 228 - Gloss( gloss, sw, sh, j / 4, width, height ) / 4;
			map[j + 2] = map[j + 3] = (byte)roughness;
		}
		return map;
	}
}
