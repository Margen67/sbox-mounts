namespace RuneScape;

internal sealed record ModelData(bool modern,
	int vertices,
	int faces,
	int textures,
	int flags,
	int priority,
	int alpha,
	int skins,
	int textured,
	int labels,
	int dx,
	int dy,
	int dz,
	int indexSize,
	int mapSize,
	Buffer530 r,
	byte[] mask,
	byte[] modes,
	byte[] codes,
	byte[] faceGroups,
	byte[] bones,
	byte[] opacity,
	Buffer530 indices,
	int[] textureIds,
	Buffer530 map,
	int[] colors)
{
	public static ModelData Read(byte[] bytes)
	{
		bool modern = bytes[^1] == 255 && bytes[^2] == 255;
		var footer = new Buffer530( bytes, bytes.Length - (modern ? 23 : 18) );
		int vertices = footer.Short(), faces = footer.Short(), textures = footer.Byte();
		int flags = footer.Byte(), priority = footer.Byte(), alpha = footer.Byte(), skins = footer.Byte();
		int textured = modern ? footer.Byte() : 0, labels = footer.Byte();
		int dx = footer.Short(), dy = footer.Short(), dz = footer.Short();
		int indexSize = footer.Short(), mapSize = modern ? footer.Short() : 0;
		var r = new Buffer530( bytes, modern ? textures : 0 );
		var mask = r.Take( vertices );
		var modes = modern && (flags & 1) != 0 ? r.Take( faces ) : new byte[faces];
		var codes = r.Take( faces );
		if ( priority == 255 ) r.Skip( faces );
		var faceGroups = skins != 0 ? r.Take(faces) : null;
		if ( !modern && (flags & 1) != 0 ) modes = r.Take( faces );
		var bones = labels == 1 ? r.Take( vertices ) : new byte[vertices];
		var opacity = alpha != 0 ? r.Take( faces ) : new byte[faces];
		var indices = new Buffer530( r.Take( indexSize ) );
		int[] textureIds = textured != 0 ? r.Shorts( faces ) : new int[faces];
		var map = new Buffer530( r.Take( mapSize ) );
		var colors = r.Shorts( faces );
		return new(modern, vertices, faces, textures, flags, priority, alpha, skins, textured, labels, dx, dy, dz, indexSize, mapSize, r, mask, modes, codes, faceGroups, bones, opacity, indices, textureIds, map, colors);
	}
}
