using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Sandbox.Diagnostics;

namespace Editor;

/// <summary>
/// Runtime-only Chinese editor translation. Uses the bundled Harmony 2.4.2
/// (loaded into the editor process) to intercept common widget text paths.
/// It never modifies s&box files on disk.
/// </summary>
public static class EditorZhBootstrap
{
	private const string HarmonyId = "local.sbox-editor-zh-cn";
	private static readonly Logger Log = new( "EditorZh" );
	private static readonly HashSet<MethodBase> Patched = new();
	private static readonly HashSet<Menu> SeenMenus = new( ReferenceEqualityComparer.Instance );

	private static object _harmony;
	private static Type _harmonyType;
	private static MethodInfo _prefixMethod;
	private static MethodInfo _firstArgMethod;
	private static MethodInfo _postfixMethod;
	private static bool _installed;
	private static bool _metadataAttempted;
	private static int _attempts;
	private static int _refreshFrames;
	private static int _getterFailureLogs;
	private static int _dockRefreshCounter;

	/// <summary>
	/// Runs when the editor assembly loads, before the editor window is normally
	/// constructed. This is what lets text assigned during initial UI creation
	/// pass through the Harmony prefixes.
	/// </summary>
	[ModuleInitializer]
	internal static void OnModuleLoad()
	{
		TryInstall( "module-init" );
	}

	[EditorEvent.Hotload]
	private static void OnHotload()
	{
		_installed = false;
		_metadataAttempted = false;
		_attempts = 0;
		Patched.Clear();
		SeenMenus.Clear();
		_harmony = null;
		_harmonyType = null;
		EditorZhTranslator.ClearMissingTexts();
		TryInstall( "hotload" );
	}

	[EditorEvent.Frame]
	private static void OnFrame()
	{
		if ( !_installed )
		{
			if ( _attempts < 10 )
				TryInstall( "frame" );
			return;
		}

		if ( !_metadataAttempted )
		{
			_metadataAttempted = true;
			TryPatchMetadata();
		}

		if ( _refreshFrames > 0 )
		{
			_refreshFrames--;
			RefreshExistingUi();
		}
		else if ( ++_dockRefreshCounter % 30 == 0 )
		{
			// Inspector and tool windows are sometimes created hidden, so they
			// weren't in the startup widget tree. Only touch dock titles here:
			// never re-translate arbitrary content labels after the user starts
			// editing (a scene object could legitimately be called "Lighting").
			RefreshLateDockTitles();
		}
	}

	private static void TryInstall( string reason )
	{
		_attempts++;
		try
		{
			if ( _harmony is null )
			{
				var harmonyAssembly = LoadHarmonyAssembly();
				_harmonyType = harmonyAssembly.GetType( "HarmonyLib.Harmony", true );
				var harmonyMethodType = harmonyAssembly.GetType( "HarmonyLib.HarmonyMethod", true );
				_harmony = Activator.CreateInstance( _harmonyType, HarmonyId );

				_prefixMethod = typeof( EditorZhBootstrap ).GetMethod( nameof( TranslateArgument ), BindingFlags.Static | BindingFlags.NonPublic );
				_firstArgMethod = typeof( EditorZhBootstrap ).GetMethod( nameof( TranslateFirstArgument ), BindingFlags.Static | BindingFlags.NonPublic );
				_postfixMethod = typeof( EditorZhBootstrap ).GetMethod( nameof( TranslateResult ), BindingFlags.Static | BindingFlags.NonPublic );

				UnpatchOwnPatches();
				PatchSetters( harmonyMethodType );
				PatchMenuAndNativeText( harmonyMethodType );
			}

			_installed = true;
			_refreshFrames = 8;
			EditorZhTranslator.Reload();
			Log.Info( $"Editor Chinese patch installed ({reason}, {Patched.Count} methods)." );
		}
		catch ( Exception ex )
		{
			Log.Warning( ex, $"Editor Chinese patch install failed ({reason}): {Describe( ex )}" );
		}
	}

	private static string Describe( Exception ex )
	{
		if ( ex is TargetInvocationException { InnerException: not null } invocation )
			return invocation.InnerException.ToString();
		return ex.ToString();
	}

	private static Assembly LoadHarmonyAssembly()
	{
		var alreadyLoaded = AppDomain.CurrentDomain.GetAssemblies()
			.FirstOrDefault( a => string.Equals( a.GetName().Name, "0Harmony", StringComparison.OrdinalIgnoreCase ) );
		if ( alreadyLoaded is not null )
			return alreadyLoaded;

		var candidates = new List<string>();
		var engineRoot = EditorZhTranslator.FindEngineRoot();
		if ( !string.IsNullOrWhiteSpace( engineRoot ) )
			candidates.Add( Path.Combine( engineRoot, "editor-plugins", "sbox-editor-zh", "0Harmony.dll" ) );
		candidates.Add( Path.Combine( AppContext.BaseDirectory, "0Harmony.dll" ) );
		var assemblyDirectory = Path.GetDirectoryName( typeof( EditorZhBootstrap ).Assembly.Location );
		if ( !string.IsNullOrWhiteSpace( assemblyDirectory ) )
			candidates.Add( Path.Combine( assemblyDirectory, "0Harmony.dll" ) );

		foreach ( var path in candidates.Distinct( StringComparer.OrdinalIgnoreCase ) )
		{
			if ( File.Exists( path ) )
			{
				Log.Info( $"Loading Harmony from '{path}'." );
				return Assembly.LoadFrom( path );
			}
		}

		throw new FileNotFoundException( "0Harmony.dll was not found in the s&box editor-plugins folder. Re-extract the release archive and copy its folders into the s&box root.", candidates.FirstOrDefault() );
	}

	private static void UnpatchOwnPatches()
	{
		try
		{
			var unpatch = _harmonyType.GetMethods( BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance )
				.FirstOrDefault( x => x.Name == "UnpatchAll" && x.GetParameters() is { Length: 1 } p && p[0].ParameterType == typeof( string ) );
			unpatch?.Invoke( unpatch.IsStatic ? null : _harmony, new object[] { HarmonyId } );
		}
		catch
		{
		}
	}

	private static HarmonyMethodHandle MakeHarmonyMethod( Type harmonyMethodType, MethodInfo patch )
	{
		return new HarmonyMethodHandle( Activator.CreateInstance( harmonyMethodType, patch ) );
	}

	private readonly struct HarmonyMethodHandle
	{
		public readonly object Value;
		public HarmonyMethodHandle( object value ) => Value = value;
	}

	private static MethodInfo FindPatchMethod()
	{
		return _harmonyType.GetMethods( BindingFlags.Public | BindingFlags.Instance )
			.First( x => x.Name == "Patch"
				&& x.GetParameters().Length >= 3
				&& x.GetParameters()[0].ParameterType == typeof( MethodBase ) );
	}

	private static bool PatchMethod( MethodBase target, bool postfix, object prefixOrPostfix )
	{
		if ( target is null || !Patched.Add( target ) )
			return false;

		var patch = FindPatchMethod();
		var args = patch.GetParameters().Select( _ => (object)null ).ToArray();
		args[0] = target;
		if ( postfix )
			args[2] = prefixOrPostfix;
		else
			args[1] = prefixOrPostfix;
		patch.Invoke( _harmony, args );
		return true;
	}

	private static void TryPatchSetter( Type type, string propertyName, object harmonyMethod )
	{
		try
		{
			var setter = type?.GetProperty( propertyName, BindingFlags.Public | BindingFlags.Instance )?.SetMethod;
			if ( setter is not null )
				PatchMethod( setter, false, harmonyMethod );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"Skipped setter {type?.FullName}.{propertyName}: {ex.Message}" );
		}
	}

	private static void PatchSetters( Type harmonyMethodType )
	{
		var setterPatch = MakeHarmonyMethod( harmonyMethodType, _prefixMethod ).Value;

		TryPatchSetter( typeof( Button ), nameof( Button.Text ), setterPatch );
		TryPatchSetter( typeof( Label ), nameof( Label.Text ), setterPatch );
		TryPatchSetter( typeof( Checkbox ), nameof( Checkbox.Text ), setterPatch );
		TryPatchSetter( typeof( LineEdit ), nameof( LineEdit.PlaceholderText ), setterPatch );
		TryPatchSetter( typeof( Option ), nameof( Option.Text ), setterPatch );
		TryPatchSetter( typeof( Option ), nameof( Option.ToolTip ), setterPatch );
		TryPatchSetter( typeof( Option ), nameof( Option.StatusTip ), setterPatch );
		TryPatchSetter( typeof( Menu ), nameof( Menu.Title ), setterPatch );
		TryPatchSetter( typeof( Menu ), nameof( Menu.ToolTip ), setterPatch );
		TryPatchSetter( typeof( Widget ), nameof( Widget.WindowTitle ), setterPatch );
		TryPatchSetter( typeof( Widget ), nameof( Widget.ToolTip ), setterPatch );
		TryPatchSetter( typeof( Widget ), nameof( Widget.StatusTip ), setterPatch );
		TryPatchSetter( typeof( AdvancedDropdownItem ), nameof( AdvancedDropdownItem.Title ), setterPatch );
		TryPatchSetter( typeof( AdvancedDropdownItem ), nameof( AdvancedDropdownItem.Description ), setterPatch );
		TryPatchSetter( typeof( AdvancedDropdownItem ), nameof( AdvancedDropdownItem.Tooltip ), setterPatch );
		TryPatchSetter( typeof( AdvancedDropdownWidget ), nameof( AdvancedDropdownWidget.RootTitle ), setterPatch );
		TryPatchSetter( typeof( AdvancedDropdownWidget ), nameof( AdvancedDropdownWidget.SearchPlaceholderText ), setterPatch );

		var nested = typeof( AdvancedDropdownWidget ).GetNestedType( "ItemEntry", BindingFlags.Public | BindingFlags.NonPublic );
		if ( nested is not null )
			TryPatchSetter( nested, "Text", setterPatch );
		var category = typeof( AdvancedDropdownWidget ).GetNestedType( "CategoryEntry", BindingFlags.Public | BindingFlags.NonPublic );
		if ( category is not null )
			TryPatchSetter( category, "Category", setterPatch );
	}

	private static void PatchMenuAndNativeText( Type harmonyMethodType )
	{
		var firstArgumentPatch = MakeHarmonyMethod( harmonyMethodType, _firstArgMethod ).Value;

		PatchFirstStringMethods( typeof( MenuBar ), firstArgumentPatch, "AddMenu", "AddOption", "FindOrCreateMenu" );
		PatchFirstStringMethods( typeof( Menu ), firstArgumentPatch, "AddOption", "FindOrCreateMenu", "AddHeading" );

		PatchNativeStringMethod( "Native.QAction", "setText", firstArgumentPatch );
		PatchNativeStringMethod( "Native.CAction", "setText", firstArgumentPatch );
		PatchNativeStringMethod( "Native.QMenu", "setTitle", firstArgumentPatch );
		PatchNativeStringMethod( "Native.QMenu", "setWindowTitle", firstArgumentPatch );
		PatchNativeStringMethod( "Native.QWidget", "setToolTip", firstArgumentPatch );
		PatchNativeStringMethod( "Native.QFrame", "setToolTip", firstArgumentPatch );
		PatchNativeStringMethod( "Native.QLabel", "setToolTip", firstArgumentPatch );
		PatchNativeStringMethod( "Native.QLineEdit", "setToolTip", firstArgumentPatch );
	}

	private static void PatchFirstStringMethods( Type type, object harmonyMethod, params string[] methodNames )
	{
		foreach ( var method in type.GetMethods( BindingFlags.Public | BindingFlags.Instance ) )
		{
			if ( !methodNames.Contains( method.Name ) )
				continue;
			var parameters = method.GetParameters();
			if ( parameters.Length > 0 && parameters[0].ParameterType == typeof( string ) )
				PatchMethod( method, false, harmonyMethod );
		}
	}

	private static void PatchNativeStringMethod( string typeName, string methodName, object harmonyMethod )
	{
		try
		{
			var type = typeof( Widget ).Assembly.GetType( typeName, false );
			if ( type is null )
				return;

			foreach ( var method in type.GetMethods( BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic ) )
			{
				var parameters = method.GetParameters();
				if ( method.Name == methodName && parameters.Length == 1 && parameters[0].ParameterType == typeof( string ) )
					PatchMethod( method, false, harmonyMethod );
			}
		}
		catch ( Exception ex )
		{
			Log.Warning( $"Skipped native patch {typeName}.{methodName}: {ex.Message}" );
		}
	}

	private static void TranslateArgument( ref string value )
	{
		value = EditorZhTranslator.Translate( value );
	}

	private static void TranslateFirstArgument( ref string __0 )
	{
		__0 = EditorZhTranslator.Translate( __0 );
	}

	private static void TranslateResult( ref string __result )
	{
		__result = EditorZhTranslator.Translate( __result );
	}

	private static Type FindLoadedType( string fullName )
	{
		foreach ( var assembly in AppDomain.CurrentDomain.GetAssemblies() )
		{
			try
			{
				var type = assembly.GetType( fullName, false );
				if ( type is not null )
					return type;
			}
			catch
			{
			}
		}
		return null;
	}

	private static void TryPatchMetadata()
	{
		try
		{
			var harmonyMethodType = _harmony is null ? null : _harmony.GetType().Assembly.GetType( "HarmonyLib.HarmonyMethod", true );
			if ( harmonyMethodType is null )
				return;

			var postfixPatch = MakeHarmonyMethod( harmonyMethodType, _postfixMethod ).Value;
			PatchStringGetters( FindLoadedType( "Sandbox.TypeDescription" ), postfixPatch, "Title", "Description", "Group" );
			PatchStringGetters( FindLoadedType( "Sandbox.MemberDescription" ), postfixPatch, "Title", "Description", "Group" );

			var formatter = FindLoadedType( "Editor.ControlSheetFormatter" );
			if ( formatter is null )
			{
				Log.Info( "ControlSheetFormatter not loaded yet; inspector metadata patches limited to type/member descriptions." );
				return;
			}

			MethodInfo tooltip = null;
			Type serializedPropertyType = null;
			foreach ( var method in formatter.GetMethods( BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic ) )
			{
				if ( method.Name == "GetPropertyToolTip" && method.ReturnType == typeof( string ) && method.GetParameters().Length > 0 )
				{
					tooltip = method;
					serializedPropertyType = method.GetParameters()[0].ParameterType;
					break;
				}
			}

			if ( tooltip is not null )
			{
				PatchMethod( tooltip, true, postfixPatch );
				if ( serializedPropertyType is not null )
					PatchAssignableStringGetters( serializedPropertyType, postfixPatch, "DisplayName", "Description", "GroupName" );
			}
			Log.Info( $"Editor Chinese metadata patches installed ({Patched.Count} methods total)." );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"Editor Chinese metadata patches failed: {ex.Message}" );
		}
	}

	private static void PatchAssignableStringGetters( Type baseType, object harmonyMethod, params string[] propertyNames )
	{
		foreach ( var assembly in AppDomain.CurrentDomain.GetAssemblies() )
		{
			Type[] types;
			try
			{
				types = assembly.GetTypes();
			}
			catch ( ReflectionTypeLoadException ex )
			{
				types = ex.Types.Where( t => t is not null ).ToArray();
			}
			catch
			{
				continue;
			}

			foreach ( var type in types )
			{
				if ( baseType.IsAssignableFrom( type ) )
					PatchStringGetters( type, harmonyMethod, propertyNames );
			}
		}
	}

	private static void PatchStringGetters( Type type, object harmonyMethod, params string[] propertyNames )
	{
		if ( type is null )
			return;

		foreach ( var propertyName in propertyNames )
		{
			try
			{
				var getter = type.GetProperty( propertyName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static )?.GetMethod;
				if ( getter is not null && getter.ReturnType == typeof( string ) )
				{
					// Harmony cannot patch an override method; patch the virtual base
					// declaration instead, which also catches every override at runtime.
					if ( getter.IsVirtual )
						getter = getter.GetBaseDefinition();
					PatchMethod( getter, true, harmonyMethod );
				}
			}
			catch ( Exception ex )
			{
				if ( _getterFailureLogs++ < 2 )
					Log.Warning( $"Skipped getter {type.FullName}.{propertyName}: {Describe( ex )}" );
			}
		}
	}

	private static void RefreshExistingUi()
	{
		try
		{
			var mainType = FindLoadedType( "Editor.EditorMainWindow" );
			var main = mainType?.GetField( "Current", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic )?.GetValue( null ) as Widget;
			if ( main is null || !main.IsValid )
				return;

			ApplyToExistingWidgets( main );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"Editor Chinese existing-UI refresh failed: {Describe( ex )}" );
			_refreshFrames = 0;
		}
	}

	/// <summary>
	/// Text assigned before this assembly was loaded has already missed the
	/// setters. Re-submit only UI fields whose current value exactly matches a
	/// dictionary entry, then stop after a few startup frames.
	/// </summary>
	private static void ApplyToExistingWidgets( Widget root )
	{
		var stack = new Stack<Widget>();
		var seen = new HashSet<Widget>( ReferenceEqualityComparer.Instance );
		stack.Push( root );

		while ( stack.Count > 0 )
		{
			var widget = stack.Pop();
			if ( widget is null || !widget.IsValid || !seen.Add( widget ) )
				continue;

			try
			{
				if ( widget is Menu menu )
				{
					RefreshMenu( menu );
				}
				else
				{
					if ( widget is Label label && !string.IsNullOrEmpty( label.Text ) )
						label.Text = EditorZhTranslator.Translate( label.Text );

					if ( widget is Checkbox checkbox && !string.IsNullOrEmpty( checkbox.Text ) )
						checkbox.Text = EditorZhTranslator.Translate( checkbox.Text );

					if ( widget is Button button && !string.IsNullOrEmpty( button.Text ) )
						button.Text = EditorZhTranslator.Translate( button.Text );

					if ( widget is LineEdit lineEdit && !string.IsNullOrEmpty( lineEdit.PlaceholderText ) )
						lineEdit.PlaceholderText = EditorZhTranslator.Translate( lineEdit.PlaceholderText );

					if ( !string.IsNullOrEmpty( widget.WindowTitle ) )
						widget.WindowTitle = EditorZhTranslator.Translate( widget.WindowTitle );

					if ( !string.IsNullOrEmpty( widget.ToolTip ) )
						widget.ToolTip = EditorZhTranslator.Translate( widget.ToolTip );

					if ( !string.IsNullOrEmpty( widget.StatusTip ) )
						widget.StatusTip = EditorZhTranslator.Translate( widget.StatusTip );

					// A few anonymous editor widgets expose their own writable Title
					// property (for example the viewport sub-tool caption).
					var titleProperty = widget.GetType().GetProperty( "Title", BindingFlags.Public | BindingFlags.Instance );
					if ( titleProperty is not null && titleProperty.PropertyType == typeof( string ) && titleProperty.CanWrite )
					{
						var title = titleProperty.GetValue( widget ) as string;
						if ( !string.IsNullOrEmpty( title ) )
							titleProperty.SetValue( widget, EditorZhTranslator.Translate( title ) );
					}
				}
			}
			catch ( Exception ex )
			{
				Log.Warning( $"Skipped existing widget {widget.GetType().Name}: {Describe( ex )}" );
			}

			foreach ( var child in widget.Children )
				stack.Push( child );
		}
	}

	private static void RefreshLateDockTitles()
	{
		try
		{
			var mainType = FindLoadedType( "Editor.EditorMainWindow" );
			var main = mainType?.GetField( "Current", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic )?.GetValue( null ) as Widget;
			if ( main is null || !main.IsValid )
				return;

			var stack = new Stack<Widget>();
			var seen = new HashSet<Widget>( ReferenceEqualityComparer.Instance );
			stack.Push( main );
			while ( stack.Count > 0 )
			{
				var widget = stack.Pop();
				if ( widget is null || !widget.IsValid || !seen.Add( widget ) )
					continue;

				if ( widget is DockWidget && !string.IsNullOrEmpty( widget.WindowTitle ) )
					widget.WindowTitle = EditorZhTranslator.Translate( widget.WindowTitle );

				foreach ( var child in widget.Children )
					stack.Push( child );
			}
		}
		catch
		{
		}
	}

	private static void RefreshMenu( Menu menu )
	{
		if ( menu is null || !menu.IsValid || !SeenMenus.Add( menu ) )
			return;

		try
		{
			// Keep the plugin's own control menu readable in both language modes.
			var isOwnMenu = string.Equals( menu.Title, "编辑器汉化", StringComparison.Ordinal );
			if ( !isOwnMenu )
			{
				menu.Title = EditorZhTranslator.Translate( menu.Title );
				menu.ToolTip = EditorZhTranslator.Translate( menu.ToolTip );
				SetNativeText( menu, "_menu", "setTitle", menu.Title );
			}

			var options = GetPrivateFieldValue( menu, "Options" ) as IEnumerable;
			if ( options is not null )
			{
				foreach ( var item in options )
				{
					if ( item is not Option option || !option.IsValid )
						continue;

					if ( !isOwnMenu )
					{
						option.Text = EditorZhTranslator.Translate( option.Text );
						option.ToolTip = EditorZhTranslator.Translate( option.ToolTip );
						option.StatusTip = EditorZhTranslator.Translate( option.StatusTip );
						SetNativeText( option, "_action", "setText", option.Text );
					}
					UpdateToggleOption( option );
				}
			}

			var children = GetPrivateFieldValue( menu, "Menus" ) as IEnumerable;
			if ( children is not null )
			{
				foreach ( var item in children )
				{
					if ( item is Menu child )
						RefreshMenu( child );
				}
			}
		}
		catch ( Exception ex )
		{
			Log.Warning( $"Skipped menu '{menu.Title}': {ex.Message}" );
		}
	}

	private static void UpdateToggleOption( Option option )
	{
		if ( option.Text is not ( "切换回英文" or "切换回中文" ) )
			return;

		var label = EditorZhTranslator.IsEnabled ? "切换回英文" : "切换回中文";
		if ( option.Text == label )
			return;

		option.Text = label;
		SetNativeText( option, "_action", "setText", label );
	}

	private static object GetPrivateFieldValue( object target, string fieldName )
	{
		for ( var type = target.GetType(); type is not null; type = type.BaseType )
		{
			var field = type.GetField( fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly );
			if ( field is not null )
				return field.GetValue( target );
		}
		return null;
	}

	private static void SetNativeText( object target, string fieldName, string methodName, string value )
	{
		if ( string.IsNullOrEmpty( value ) )
			return;

		try
		{
			var native = GetPrivateFieldValue( target, fieldName );
			var method = native?.GetType().GetMethod( methodName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof( string ) }, null );
			method?.Invoke( native, new object[] { value } );
		}
		catch
		{
		}
	}

	// -----------------------------------------------------------------
	// Menu commands
	// -----------------------------------------------------------------

	[Menu( "Editor", "编辑器汉化/重新加载词库", "translate" )]
	public static void ReloadDictionary()
	{
		EditorZhTranslator.Reload();
		SeenMenus.Clear();
		_refreshFrames = 8;
		Log.Info( "Editor Chinese dictionary reloaded." );
	}

	[Menu( "Editor", "编辑器汉化/切换回英文", "translate" )]
	public static void ToggleLanguage()
	{
		var enableChinese = !EditorZhTranslator.IsEnabled;
		EditorZhTranslator.SetEnabled( enableChinese );
		SeenMenus.Clear();
		_refreshFrames = 8;
		Log.Info( enableChinese
			? "EditorZh switched back to Chinese."
			: "EditorZh switched to English; the menu item is now 切换回中文." );
	}

	[Menu( "Editor", "编辑器汉化/清除未翻译记录", "delete" )]
	public static void ClearMissing()
	{
		EditorZhTranslator.ClearMissingTexts();
		Log.Info( "Editor Chinese missing-text records cleared." );
	}

	[Menu( "Editor", "编辑器汉化/输出未翻译文本", "list" )]
	public static void PrintMissing()
	{
		var missing = EditorZhTranslator.GetMissingTexts();
		Log.Info( $"EditorZh: {missing.Length} untranslated UI string(s)." );
		foreach ( var text in missing )
			Log.Info( $"EditorZh [missing] {text}" );
	}

	[Menu( "Editor", "编辑器汉化/状态", "info" )]
	public static void PrintStatus()
	{
		Log.Info( $"EditorZh status: installed={_installed}, dictionary={EditorZhTranslator.DictionaryPath}, entries={EditorZhTranslator.EntryCount}, patchedMethods={Patched.Count}, missing={EditorZhTranslator.GetMissingTexts().Length}." );
	}
}
