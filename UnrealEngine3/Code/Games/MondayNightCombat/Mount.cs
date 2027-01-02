namespace UnrealEngine3.MondayNightCombat;

public sealed class Mount : GameMount
{
	public override string Ident => "mondaynightcombat";
	public override string Title => "Monday Night Combat";
	public override long? SteamAppId => 63200;

	protected override string Directory => "HostileGame/CookedOriginal/Packages";
	protected override int PackageVersion => 638;
	internal override float Scale => 1f / 2.54f;

	protected override void RegisterMaps( MountContext context, BaseFileSystem source, int version )
	{
		const string directory = "HostileGame/CookedOriginal/Maps";
		foreach ( var file in source.FindFile( directory, "*.hmap" ) )
		{
			string name = Path.GetFileNameWithoutExtension( file );
			string title = name switch
			{
				"DLC1_AmmoMule" => "AmmoMule Arena",
				"DLC1_Grenade3" => "Grenade III Arena",
				"DLC1_LazerRazor" => "LazeRazor Arena",
				"DLC1_Sprintz" => "Sprintz Arena",
				"DLC1_Spunky" => "Spunky Cola Arena",
				"DLC1_SteelPeel" => "Steel Peel Arena",
				"DLC1_Survivitol" => "Survivitol Arena",
				"DLC2_UncleTullys" => "Uncle Tully's Funland",
				"HappyValentines" => "Happy Valentine's Day",
				"HostileEntry" => "Entry",
				"HostileLobby" => "Lobby",
				_ => name
			};
			var map = new Arena( source, $"{directory}/{file}", version, title );
			if ( name is "HostileEntry" or "HostileLobby" or "HappyValentines" ) map.Flags = ResourceFlags.DeveloperOnly;
			context.Add( ResourceType.Scene, $"maps/{name}", map );
		}
	}

	protected override bool IncludePackage( string name )
	{
		if ( name.Contains( "Effects", StringComparison.OrdinalIgnoreCase ) ) return false;
		return name is "HAssaultAnim" or "HHeavyAnim" or "HSniperAnim" or "HSpecOpsAnim" or "HSpecOpsAnimRM"
			or "HSupportAnim" or "HTankAnim" or "HPitGirlAnim" or "HMascotAnim" or "HDLC1levelAnim" or "HAnimMenu" or "HAnimTutorial"
			|| name.StartsWith( "HW", StringComparison.Ordinal ) || name.StartsWith( "HFodder", StringComparison.Ordinal )
			|| name.StartsWith( "HDeco", StringComparison.Ordinal ) || name.EndsWith( "Class", StringComparison.Ordinal )
			|| name is "Haddons" or "Haddons_Textures" or "HBuildcover" or "HChar_All" or "HConstruction" or "HCrowd" or "HDLC1" or "HDLC2"
			or "HD1_Deco_Signs" or "HExplosive" or "HFireBase" or "HGearCrimson" or "HGearRetro" or "HGrenade"
			or "HHazards" or "HJuicebotAnim" or "HPowerCore" or "HPRocket" or "HShared" or "HTraps"
			or "HTurrets" or "HVendingMachines" or "HVerySerious";
	}

	protected override bool IncludeModel( string package, string name, bool skeletal )
	{
		// Leave out level shells, particle geometry, placeholders and obsolete character rigs.
		if ( package == "HCrowd" ) return false;
		if ( package == "HWMunitions" && name is not ("S_Hpickup_juicebot" or "sk_HweapMunitions") ) return false;
		if ( skeletal )
			return name is not ("sk_mnc" or "sk_Pickup" or "sk_PHYdummy" or "sk_test" or "sk_HWeapBat" or "sk_fodder_heavy(OLD)" or "sk_fodder_heavy"
				or "SK_HSwordOLD" or "SK_HWeapMiniGunxx" or "sk_fodderweapon" or "sk_mnc_logo" or "SK_Mirror_Break"
				or "sk_trail01" or "sk_trail02" or "sk_holo_skillpick" or "sk_Blimp");

		return package switch
		{
			"HDeco" => name.StartsWith( "S_Box" ) || name.StartsWith( "S_HDeco_" ) || name.StartsWith( "funhouse_mirror" )
				|| name is "corner_mirror" or "S_Crate_Large" or "S_Smiling_Sphere" or "S_Airship_adpanel_arm",
			"HDeco_FDArena" => name.StartsWith( "S_FDArena_Monitor" ) || name is "S_FDArena_Barrier1" or "S_FDArena_Barrier2",
			"HDeco_FDArena2" => name is "S_bridge_console" or "S_annihilator_disc",
			"HDeco_Logos" => name is not ("s_ammomule" or "S_MNC_logo" or "S_Airship_Billboard"),
			"HDeco_Floors" or "HDeco_Buildings" or "HDeco_Buildings2" => false,
			"HDLC1" => name is "S_churro" or "S_laserazor_prop" or "S_spunkycan",
			"HDLC2" or "HVerySerious" => false,
			_ => name is not ("FodderEndorsementMesh" or "FodderEndorsementSign" or "S_ShieldSphere" or "BuildCoverGlowA"
				or "S_HPowerCoreShieldSphere" or "JetFlameShapeAccents" or "s_DeathBlossom"
				or "TestJetFlameCylinder" or "HeadShotTarget")
		};
	}

	// The aim-offset sets omit their preview mesh. The old heavy bot set points at Assault.
	internal override string AnimationModel( string package, string set, string preview ) => set switch
	{
		"as_heavy_aimoffsets" => "HHeavyClass.SK_Heavy",
		"as_specops_aimoffsets" => "HSpecOpsClass.sk_assassin",
		"as_sniper_aimoffsets" => "HSniperClass.sk_sniperTEST",
		"as_tank_aimoffsets" => "HTankClass.sk_tank",
		"as_fodderhvy2" => null,
		_ => preview
	};

	// The original packages reference two materials added by later patches.
	// Use their matching base skins when loading the original mesh exports.
	internal override string ResolveMaterial( string path ) => path switch
	{
		"HMascotClass/Material/M_Char_Mascot_Jetpack_Loverboy" => "HMascotClass/Material/M_Char_Mascot_Jetpack",
		"HWMunitions/Materials/M_Orange" => "HJuicebotAnim/Material/M_juicebot",
		_ => path
	};

	// These variants ship without a local physics asset and share the corresponding chassis.
	internal override (string Package, string Asset) SharedPhysics( string model ) => model switch
	{
		"sk_sniperTEST" or "sk_PitGirl" => ("HSpecOpsClass", "sk_lightchassis_PhysicsAsset"),
		"sk_loverboy" => ("HMascotClass", "sk_mascot_PhysicsAsset"),
		"sk_support_addon" => ("HSupportClass", "sk_support_PhysicsAsset"),
		"sk_juicebot" => ("HJuicebotAnim", "sk_juicebot_PhysicsAsset"),
		_ => default
	};

	internal override Material CreateMaterial( string path, MaterialData data ) => Surface.Create( this, path, data );
}
