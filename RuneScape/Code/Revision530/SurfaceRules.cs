namespace RuneScape;

internal static partial class SurfaceRules
{
	public readonly record struct Hazard(string Type,float Amount,float Interval);
	// Null inherits. Solid 0 disables, 1 forces, 2 blocks everything except players.
	public readonly record struct Rule(byte? Surface = null,byte? Solid = null,Hazard? Damage = null)
	{
		public Rule Over(Rule fallback) => new(Surface ?? fallback.Surface,Solid ?? fallback.Solid,Damage ?? fallback.Damage);
	}

	public sealed record Patch(bool Boundaries = true,float Width = 0,float BaseHeight = 0,float UndersideWidth = 0,float UndersideExtension = 0,
		float MinHeight = float.NegativeInfinity,float MaxHeight = float.PositiveInfinity,
		float MinHeightPercent = 0,float MaxHeightPercent = 100,float MinAbsNormalZ = -1,float MaxAbsNormalZ = 1,
		float MinArea = 0,float MaxArea = float.PositiveInfinity,float MaxWidth = float.PositiveInfinity)
	{
		public bool Matches(float height,float span,float normal,float area,float width) =>
			Boundaries && height > MinHeight && height <= MaxHeight &&
			height >= span*(MinHeightPercent/100) && height <= span*(MaxHeightPercent/100) &&
			normal > MinAbsNormalZ && normal <= MaxAbsNormalZ && area >= MinArea && area <= MaxArea && width <= MaxWidth;
	}

	public static bool Mapped(int model,int texture) =>
		Global(texture) != default || Specific(model,texture) != default || Textured(model) != default || Base(model) != default;

	public static Rule Resolve(int model,int texture,int hsl,int alpha)
	{
		var rule = Base(model);
		if ( texture >= 0 )
			rule = Specific(model,texture).Over(Textured(model)).Over(rule).Over(Global(texture));
		if ( !HasColors(model) ) return rule;
		return ColorRule(model,FaceColor(hsl,alpha)).Over(rule);
	}

	internal static uint FaceColor(int hsl,int alpha) =>
		(uint)CacheModel.Channel(hsl,1.0/3)<<24 | (uint)CacheModel.Channel(hsl,0)<<16 |
			(uint)CacheModel.Channel(hsl,-1.0/3)<<8 | (uint)(255-alpha);
}
