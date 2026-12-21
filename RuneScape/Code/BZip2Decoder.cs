using System;
using System.IO;

// Adapted from GoldSrc/Code/Nexon/BZip2Decoder.cs in this repository.
namespace RuneScape;

/// <summary>
/// Minimal self-contained BZip2 decompressor.
/// Pipeline: Huffman → MTF → inverse BWT → RLE.
/// </summary>
internal static class BZip2Decoder
{
	public static void Decompress( Stream input, Stream output )
	{
		int buf = 0, live = 0;

		uint Bits( int n )
		{
			while ( live < n )
			{
				int b = input.ReadByte();
				if ( b < 0 ) throw new EndOfStreamException();
				buf = (buf << 8) | b;
				live += 8;
			}
			live -= n;
			return (uint)((buf >> live) & ((1 << n) - 1));
		}

		if ( Bits( 24 ) != 0x425A68 ) // 'BZh'
			throw new InvalidDataException( "Not a BZip2 stream." );

		int blockSize100k = (int)Bits( 8 ) - '0';
		if ( blockSize100k < 1 || blockSize100k > 9 )
			throw new InvalidDataException( "Invalid BZip2 block size." );

		while ( true )
		{
			ulong magic = ((ulong)Bits( 24 ) << 24) | Bits( 24 );
			if ( magic == 0x177245385090 ) break;
			if ( magic != 0x314159265359 )
				throw new InvalidDataException( "Invalid BZip2 block header." );

			Bits( 32 ); // CRC
			if ( Bits( 1 ) != 0 ) throw new NotSupportedException( "Randomized BZip2 blocks." );
			int origPtr = (int)Bits( 24 );

			// Symbol map
			int nInUse = 0;
			var seqToUnseq = new byte[256];
			uint used16 = (uint)Bits( 16 );
			for ( int i = 0; i < 16; i++ )
			{
				if ( (used16 & (1u << (15 - i))) == 0 ) continue;
				uint used = (uint)Bits( 16 );
				for ( int j = 0; j < 16; j++ )
					if ( (used & (1u << (15 - j))) != 0 )
						seqToUnseq[nInUse++] = (byte)(i * 16 + j);
			}

			int alphaSize = nInUse + 2;
			int nGroups = (int)Bits( 3 ), nSelectors = (int)Bits( 15 );

			// Read + undo selector MTF
			var sel = new byte[nSelectors];
			var pos = new byte[nGroups];
			for ( int i = 0; i < nGroups; i++ ) pos[i] = (byte)i;
			for ( int i = 0; i < nSelectors; i++ )
			{
				int v = 0;
				while ( Bits( 1 ) == 1 ) v++;
				byte tmp = pos[v];
				Array.Copy( pos, 0, pos, 1, v );
				pos[0] = tmp;
				sel[i] = tmp;
			}

			// Read Huffman lengths + build decode tables
			var minLen = new int[nGroups];
			var maxLen = new int[nGroups];
			var limits = new int[nGroups][];
			var bases = new int[nGroups][];
			var perms = new int[nGroups][];

			for ( int g = 0; g < nGroups; g++ )
			{
				var len = new int[alphaSize];
				int curr = (int)Bits( 5 );
				for ( int i = 0; i < alphaSize; i++ )
				{
					while ( Bits( 1 ) == 1 ) curr += Bits( 1 ) == 0 ? 1 : -1;
					len[i] = curr;
				}

				int mn = 23, mx = 0;
				for ( int i = 0; i < alphaSize; i++ ) { mn = Math.Min( mn, len[i] ); mx = Math.Max( mx, len[i] ); }
				minLen[g] = mn; maxLen[g] = mx;

				var cnt = new int[24];
				for ( int i = 0; i < alphaSize; i++ ) cnt[len[i]]++;

				limits[g] = new int[24]; bases[g] = new int[24]; perms[g] = new int[alphaSize];
				int code = 0, pi = 0;
				for ( int l = mn; l <= mx; l++ )
				{
					bases[g][l] = pi - code;
					for ( int i = 0; i < alphaSize; i++ )
						if ( len[i] == l ) perms[g][pi++] = i;
					code += cnt[l];
					limits[g][l] = code - 1;
					code <<= 1;
				}
			}

			// Decode symbol helper
			int gNo = -1, gPos = 0, gt = 0;
			int NextSym()
			{
				if ( gPos == 0 ) { gt = sel[++gNo]; gPos = 50; }
				gPos--;
				int c = (int)Bits( minLen[gt] );
				for ( int l = minLen[gt]; l <= maxLen[gt]; l++ )
				{
					if ( c <= limits[gt][l] ) return perms[gt][bases[gt][l] + c];
					c = (c << 1) | (int)Bits( 1 );
				}
				throw new InvalidDataException( "Invalid Huffman code." );
			}

			// MTF decode + RLE for runs of zero
			int maxBlock = blockSize100k * 100000;
			var tt = new int[maxBlock];
			var unzftab = new int[256];
			var mtf = new byte[256];
			for ( int i = 0; i < 256; i++ ) mtf[i] = (byte)i;
			int nBlock = 0, eob = nInUse + 1;

			int sym = NextSym();
			while ( sym != eob )
			{
				if ( sym <= 1 )
				{
					int run = 0, n = 1;
					do { run += (sym + 1) * n; n <<= 1; sym = NextSym(); } while ( sym <= 1 );
					byte ch = seqToUnseq[mtf[0]];
					unzftab[ch] += run;
					while ( run-- > 0 ) tt[nBlock++] = ch;
				}
				if ( sym == eob ) break;

				int s = sym - 1;
				byte t = mtf[s];
				Array.Copy( mtf, 0, mtf, 1, s );
				mtf[0] = t;
				byte v = seqToUnseq[t];
				unzftab[v]++;
				tt[nBlock++] = v;
				sym = NextSym();
			}

			// Inverse BWT
			var cftab = new int[257];
			for ( int i = 0; i < 256; i++ ) cftab[i + 1] = cftab[i] + unzftab[i];
			var perm2 = new int[nBlock];
			var cnt2 = new int[256];
			for ( int i = 0; i < nBlock; i++ ) { int c = tt[i]; perm2[cftab[c] + cnt2[c]++] = i; }

			// Walk BWT + undo RLE
			int tPos = perm2[origPtr], last = -1, rep = 0;
			for ( int i = 0; i < nBlock; i++ )
			{
				byte ch = (byte)tt[tPos];
				tPos = perm2[tPos];
				if ( rep == 4 )
				{
					for ( int j = 0; j < ch; j++ ) output.WriteByte( (byte)last );
					rep = 0; last = -1; continue;
				}
				output.WriteByte( ch );
				rep = ch == last ? rep + 1 : 1;
				last = ch;
			}
		}
	}
}
