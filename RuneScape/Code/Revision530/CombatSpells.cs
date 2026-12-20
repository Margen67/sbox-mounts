namespace RuneScape;

// SpellType.getImpactAmount and the base supplied by each server CombatSpell.
// Sandbox has no character skill sheet. Use unboosted level 99 for level scaling.
internal sealed class CombatSpellPrefab(string title,string model,int maximum) : ResourceLoader<RuneScapeMount>
{
	protected override object Load() => CatalogPrefab.Create(Path,title,"Combat spells",model,true,ticks:5,spell:maximum,sequence:Sequence(title));

	static int Sequence(string name)
	{
		if ( name.StartsWith("Miasmic ") ) return name.Split(' ')[1] switch
		{
			"Rush"=>10513, "Burst"=>10516, "Blitz"=>10524, _=>10518
		};
		if ( name.EndsWith(" Rush") || name.EndsWith(" Blitz") ) return 1978;
		if ( name.EndsWith(" Burst") || name.EndsWith(" Barrage") ) return 1979;
		return 711;
	}

	public static IEnumerable<(string Title,int Maximum)> All()
	{
		string[] elements = ["Wind","Water","Earth","Fire"];
		string[] ancient = ["Smoke","Shadow","Blood","Ice","Miasmic"];
		for ( int i=1; i<=4; i++ )
		{
			string name = elements[i-1];
			yield return ($"{name} Strike",2*i);
			yield return ($"{name} Bolt",8+i);
			yield return ($"{name} Blast",12+i);
			yield return ($"{name} Wave",16+i);
		}
		for ( int i=1; i<=5; i++ )
		{
			string name = ancient[i-1];
			yield return ($"{name} Rush",14+(i==5 ? 4 : i));
			yield return ($"{name} Burst",18+(i==5 ? 6 : i));
			yield return ($"{name} Blitz",22+(i==5 ? 6 : i));
			yield return ($"{name} Barrage",26+(i==5 ? 9 : i));
		}
		yield return ("Crumble Undead",15);
		yield return ("Saradomin Strike",20);
		yield return ("Claws of Guthix",20);
		yield return ("Flames of Zamorak",20);
		yield return ("Iban Blast",25);
		yield return ("Magic Dart",19);
		yield return ("Bind",3);
		yield return ("Snare",3);
		yield return ("Entangle",5);
		foreach ( var name in new[]{"Confuse","Weaken","Curse","Vulnerability","Enfeeble","Stun"} )
			yield return (name,1);
		yield return ("Tele Block",0);
	}
}
