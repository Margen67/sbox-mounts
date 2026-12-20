namespace RuneScape;

// ClientScriptList / Component.decodeIf3. Client scripts only mutate this
// temporary interface state. Server-side object actions are dispatched separately.
internal sealed class RuneScript(Cache530 cache)
{
	internal readonly Dictionary<int,string> Text = new();
	readonly HashSet<int> hidden = new();
	readonly Dictionary<int,int> vars = new();
	readonly Stack<int> ints = new();
	readonly Stack<string> strings = new();
	int remaining = 10000;

	public IEnumerable<string> Open(int group)
	{
		var hooks = new List<(int Id,int Component,int[] Args,string[] Strings)>();
		foreach ( int file in cache.Table(3)[group] )
		{
			var r = cache.File(3,group,file);
			if ( r.Byte()!=255 ) continue;
			int component = (group<<16)|file;
			int type = r.Byte();
			if ( type>=128 ) { type &= 127; r.Text(); }
			r.Skip(10);
			int width = r.Byte(), height = r.Byte();
			r.Skip(4);
			if ( r.Byte()==1 ) hidden.Add(component);
			switch ( type )
			{
				case 0: r.Skip(5); break;
				case 3: case 9: r.Skip(6); break;
				case 4: r.Skip(2); Text[component] = r.Text(); r.Skip(8); break;
				case 5: r.Skip(15); break;
				case 6: r.Skip(22+(width==0?0:2)+(height==0?0:2)); break;
			}
			int flags = r.Byte()<<16 | r.Short();
			while ( r.Byte()!=0 ) r.Skip(3);
			r.Text();
			int options = r.Byte();
			for ( int i=0; i<(options&15); i++ ) r.Text();
			r.Skip(3*Math.Min(2,options>>4)+3);
			r.Text();
			if ( ((flags>>11)&127)!=0 ) r.Skip(6);
			int count = r.Byte();
			if ( count==0 ) continue;
			if ( r.Byte()!=0 ) throw new InvalidDataException("Invalid interface callback");
			int script = r.Int();
			var numbers = new List<int>();
			var words = new List<string>();
			for ( int i=1; i<count; i++ )
			{
				if ( r.Byte()==0 )
				{
					int value = r.Int();
					numbers.Add(value == int.MinValue+3 ? component : value);
				}
				else words.Add(r.Text());
			}
			hooks.Add((script,component,numbers.ToArray(),words.ToArray()));
		}
		foreach ( var hook in hooks )
		{
			ints.Clear(); strings.Clear();
			try { Execute(hook.Id,hook.Component,hook.Args,hook.Strings,0); }
			catch ( Exception ex )
			{
				if ( RegionStream.Debugging ) Log.Warning($"Interface {group}, RuneScript {hook.Id}: {ex.Message}");
			}
		}
		return Text.Where(p => !hidden.Contains(p.Key) && !string.IsNullOrWhiteSpace(p.Value)).Select(p=>p.Value);
	}

	void Execute(int id,int component,int[] args,string[] words,int depth)
	{
		if ( depth>=16 ) throw new InvalidDataException("Script call depth");
		var bytes = cache.Group(12,id);
		int trailer = bytes.Length-14-new Buffer530(bytes,bytes.Length-2).Short();
		var meta = new Buffer530(bytes,trailer);
		int count = meta.Int();
		if ( count<0 || count>trailer/3 ) throw new InvalidDataException("Script instruction count");
		var locals = new int[meta.Short()];
		var texts = new string[meta.Short()];
		int numbers = meta.Short(), names = meta.Short();
		if ( depth==0 ) { args.CopyTo(locals,0); words.CopyTo(texts,0); }
		else
		{
			while ( numbers>0 ) locals[--numbers] = ints.Pop();
			while ( names>0 ) texts[--names] = strings.Pop();
		}
		var script = new Buffer530(bytes);
		script.Text();
		var code = new (int Op,int Arg,string Value)[count];
		for ( int i=0; i<count; i++ )
		{
			int op = script.Short();
			code[i] = op==3 ? (op,0,script.Text()) : (op,op>=100 || op is 21 or 38 or 39 ? script.Byte() : script.Int(),null);
		}
		for ( int pc=0; pc<count; pc++ )
		{
			if ( --remaining<0 ) throw new InvalidDataException("Script execution limit");
			var (op,arg,value) = code[pc];
			int target = component;
			if ( op is >=2000 and <3000 ) { op -= 1000; target = ints.Pop(); }
			switch ( op )
			{
				case 0: ints.Push(arg); break;
				case 1: ints.Push(vars.GetValueOrDefault(arg)); break;
				case 2: vars[arg] = ints.Pop(); break;
				case 3: strings.Push(value); break;
				case 6: pc += arg; break;
				case 7: case 8: case 9: case 10: case 31: case 32:
					int b = ints.Pop(), a = ints.Pop();
					if ( op switch { 7=>a!=b, 8=>a==b, 9=>a<b, 10=>a>b, 31=>a<=b, _=>a>=b } ) pc += arg;
					break;
				case 21: return;
				case 33: ints.Push(locals[arg]); break;
				case 34: locals[arg] = ints.Pop(); break;
				case 35: strings.Push(texts[arg]); break;
				case 36: texts[arg] = strings.Pop(); break;
				case 37:
					if ( arg<0 || arg>strings.Count ) throw new InvalidDataException("String count");
					var parts = new string[arg];
					while ( arg>0 ) parts[--arg] = strings.Pop();
					if ( parts.Sum(x=>x?.Length??0)>4096 ) throw new InvalidDataException("String limit");
					strings.Push(string.Concat(parts)); break;
				case 38: ints.Pop(); break;
				case 39: strings.Pop(); break;
				case 40: Execute(arg,component,null,null,depth+1); break;
				case 1003: if ( ints.Pop()==1 ) hidden.Add(target); else hidden.Remove(target); break;
				case 1112: Text[target] = strings.Pop(); break;
				case 1602: strings.Push(Text.GetValueOrDefault(target,"")); break;
				case 4000: case 4001: case 4002: case 4003:
					int right = ints.Pop(), left = ints.Pop();
					ints.Push(op switch {4000=>left+right,4001=>left-right,4002=>left*right,_=>left/right}); break;
				case 4106: strings.Push(ints.Pop().ToString()); break;
				default: throw new InvalidDataException($"Missing opcode {op} at {pc}");
			}
		}
	}
}
