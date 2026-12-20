using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using Sandbox.Diagnostics;

namespace Editor;

/// <summary>
/// Exact-match English -> Simplified Chinese dictionary used by the editor
/// translation patches. Unknown strings are returned unchanged.
/// </summary>
public static class EditorZhTranslator
{
	private static readonly Logger Log = new( "EditorZh" );
	private static readonly object Gate = new();
	private static readonly HashSet<string> Missing = new( StringComparer.Ordinal );
	private static Dictionary<string, string> _entries = new( StringComparer.Ordinal );
	private static bool _loadAttempted;
	private static string _dictionaryPath;

	public const string LanguageCode = "zh-CN";

	public static int EntryCount => Volatile.Read( ref _entries ).Count;

	/// <summary>Where zh-cn.json was looked for (also used in diagnostics).</summary>
	public static string DictionaryPath => _dictionaryPath;

	/// <summary>
	/// Engine installation that contains this editor tools assembly. Used for a
	/// machine-wide install shared by every project opened with this s&amp;box.
	/// </summary>
	internal static string FindEngineRoot()
	{
		var seeds = new List<string>();
		try
		{
			// .../sbox/bin/managed/Sandbox.Tools.dll -> .../sbox
			var assemblyPath = typeof( Widget ).Assembly.Location;
			if ( !string.IsNullOrWhiteSpace( assemblyPath ) )
				seeds.Add( Path.GetDirectoryName( assemblyPath ) );
		}
		catch
		{
		}

		// When tools code has been hotloaded from memory, Assembly.Location can be
		// empty. These roots still point at the s&box installation that launched us.
		seeds.Add( AppContext.BaseDirectory );
		seeds.Add( Environment.CurrentDirectory );
		try
		{
			var processPath = Environment.ProcessPath;
			if ( !string.IsNullOrWhiteSpace( processPath ) )
				seeds.Add( Path.GetDirectoryName( processPath ) );
			var commandLine = Environment.GetCommandLineArgs();
			if ( commandLine.Length > 0 && !string.IsNullOrWhiteSpace( commandLine[0] ) )
				seeds.Add( Path.GetDirectoryName( commandLine[0] ) );
		}
		catch
		{
		}

		var envRoot = Environment.GetEnvironmentVariable( "FACEPUNCH_ENGINE" );
		if ( !string.IsNullOrWhiteSpace( envRoot ) )
			seeds.Add( envRoot );

		foreach ( var seed in seeds.Where( s => !string.IsNullOrWhiteSpace( s ) ) )
		{
			try
			{
				var directory = Path.GetFullPath( seed );
				// Walk up a few levels from bin/managed or .vs/output.
				for ( var depth = 0; depth < 5 && !string.IsNullOrWhiteSpace( directory ); depth++ )
				{
					if ( Directory.Exists( Path.Combine( directory, "addons", "tools", "Code" ) ) )
						return directory;
					directory = Path.GetDirectoryName( directory );
				}
			}
			catch
			{
			}
		}

		return null;
	}

	public static void Reload()
	{
		lock ( Gate )
		{
			_loadAttempted = false;
			_entries = new Dictionary<string, string>( StringComparer.Ordinal );
			Missing.Clear();
		}

		EnsureLoaded();
		var count = EntryCount;
		if ( count == 0 )
			Log.Warning( $"No translations loaded. Expected dictionary: {_dictionaryPath}" );
		else
			Log.Info( $"Loaded {count} editor translations from '{_dictionaryPath}'." );
	}

	private static void EnsureLoaded()
	{
		if ( Volatile.Read( ref _loadAttempted ) )
			return;

		lock ( Gate )
		{
			if ( _loadAttempted )
				return;

			_loadAttempted = true;
			var engineRoot = FindEngineRoot();
			var candidates = new List<string>();

			if ( !string.IsNullOrWhiteSpace( engineRoot ) )
				candidates.Add( Path.Combine( engineRoot, "editor-plugins", "sbox-editor-zh", "zh-cn.json" ) );
			candidates.Add( Path.Combine( AppContext.BaseDirectory, "editor-plugins", "sbox-editor-zh", "zh-cn.json" ) );

			_dictionaryPath = candidates.FirstOrDefault( File.Exists ) ?? candidates.FirstOrDefault() ?? "zh-cn.json";

			try
			{
				if ( !File.Exists( _dictionaryPath ) )
				{
					Log.Warning( $"Editor Chinese dictionary not found: {_dictionaryPath}" );
					return;
				}

				var json = File.ReadAllText( _dictionaryPath );
				var options = new JsonSerializerOptions
				{
					ReadCommentHandling = JsonCommentHandling.Skip,
					AllowTrailingCommas = true
				};
				var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>( json, options );
				if ( loaded is null )
					return;

				// Remove BOMs and empty/non-translated entries.
				var clean = new Dictionary<string, string>( StringComparer.Ordinal );
				foreach ( var pair in loaded )
				{
					if ( string.IsNullOrEmpty( pair.Key ) || string.IsNullOrWhiteSpace( pair.Value ) )
						continue;
					clean[pair.Key.TrimStart( '\uFEFF' )] = pair.Value;
				}

				_entries = clean;
				Log.Info( $"EditorZh dictionary loaded: {clean.Count} entries from '{_dictionaryPath}'." );
			}
			catch ( Exception ex )
			{
				Log.Warning( ex, $"Could not load editor Chinese dictionary '{_dictionaryPath}': {ex.Message}" );
			}
		}
	}

	/// <summary>
	/// Translate one exact UI string. Safe to call for every widget text setter:
	/// unknown, empty, numeric and already-Chinese values are untouched.
	/// </summary>
	public static string Translate( string text )
	{
		if ( string.IsNullOrEmpty( text ) )
			return text;

		EnsureLoaded();
		var map = Volatile.Read( ref _entries );
		if ( map.Count == 0 )
			return text;

		// Rich tooltips are small HTML fragments. Translate their text nodes
		// individually so tags, style attributes and hex colors are untouched.
		if ( text.IndexOf( '<' ) >= 0 && text.IndexOf( '>' ) >= 0 )
		{
			var markup = TranslateMarkup( text );
			if ( !ReferenceEquals( markup, text ) )
				return markup;
		}

		var start = 0;
		while ( start < text.Length && char.IsWhiteSpace( text[start] ) )
			start++;

		var end = text.Length;
		while ( end > start && char.IsWhiteSpace( text[end - 1] ) )
			end--;

		if ( end <= start )
			return text;

		var core = end - start == text.Length ? text : text.Substring( start, end - start );
		if ( map.TryGetValue( core, out var chinese ) )
			return start == 0 && end == text.Length ? chinese : text.Substring( 0, start ) + chinese + text.Substring( end );

		// Some widgets prefix their placeholder with a private-use icon glyph,
		// for example "\u2315  Search". Keep the glyph and translate the word.
		var firstAsciiLetter = -1;
		for ( var i = 0; i < core.Length; i++ )
		{
			if ( core[i] is >= 'A' and <= 'Z' or >= 'a' and <= 'z' )
			{
				firstAsciiLetter = i;
				break;
			}
		}

		if ( firstAsciiLetter > 0 && map.TryGetValue( core.Substring( firstAsciiLetter ), out var wordTranslated ) )
			return text.Substring( 0, start + firstAsciiLetter ) + wordTranslated + text.Substring( end );

		// The Scene Compiler tooltip appends a changing count, e.g. "Scene Compiler [3]".
		const string sceneCompilerPrefix = "Scene Compiler [";
		if ( core.StartsWith( sceneCompilerPrefix, StringComparison.Ordinal ) && core.EndsWith( "]", StringComparison.Ordinal ) )
		{
			var dynamicResult = "场景编译器 [" + core.Substring( sceneCompilerPrefix.Length );
			return text.Substring( 0, start ) + dynamicResult + text.Substring( end );
		}

		const string defaultValuePrefix = "Default Value: ";
		if ( core.StartsWith( defaultValuePrefix, StringComparison.Ordinal ) )
			return text.Substring( 0, start ) + "默认值：" + core.Substring( defaultValuePrefix.Length ) + text.Substring( end );

		RecordMissing( core );
		return text;
	}

	private static string TranslateMarkup( string html )
	{
		var parts = Regex.Split( html, "(<[^>]+>)" );
		var changed = false;

		for ( var i = 0; i < parts.Length; i += 2 )
		{
			var original = parts[i];
			if ( string.IsNullOrWhiteSpace( original ) )
				continue;

			var translated = Translate( original );
			if ( !string.Equals( translated, original, StringComparison.Ordinal ) )
			{
				parts[i] = translated;
				changed = true;
			}
		}

		return changed ? string.Concat( parts ) : html;
	}

	private static void RecordMissing( string text )
	{
		if ( text.Length < 2 || text.Length > 240 || text.Contains( '\n' ) || text.Contains( '\r' ) )
			return;

		// Only collect plausible English labels; skip icons, paths, numbers and names
		// that don't use ASCII words.
		var hasAsciiLetter = false;
		var hasCjk = false;
		foreach ( var c in text )
		{
			if ( c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' )
				hasAsciiLetter = true;
			else if ( c is >= '\u4e00' and <= '\u9fff' )
				hasCjk = true;
		}

		if ( !hasAsciiLetter || hasCjk || text.Any( char.IsControl ) )
			return;

		lock ( Gate )
		{
			if ( Missing.Count < 2000 )
				Missing.Add( text );
		}
	}

	public static string[] GetMissingTexts()
	{
		lock ( Gate )
		{
			return Missing.OrderBy( x => x, StringComparer.OrdinalIgnoreCase ).ToArray();
		}
	}

	public static void ClearMissingTexts()
	{
		lock ( Gate )
		{
			Missing.Clear();
		}
	}
}
