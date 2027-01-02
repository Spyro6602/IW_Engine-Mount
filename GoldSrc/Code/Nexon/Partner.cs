using GoldSrc.HalfLife;
using Sandbox.Npcs;

namespace GoldSrc.Nexon;

internal sealed record PartnerRoster( PartnerProfile[] Partner );
internal sealed record PartnerProfile( string PanelName, string BtnName, int ModelID, int TeamID, float Health, float Speed );

[Title( "Counter-Strike Nexon Partner" )]
public sealed class Partner : Follower
{
	internal static readonly NpcSounds Radio = new( Idle: "radio/ct_inpos.wav", Alert: "radio/ct_enemys.wav",
		Pain: "radio/ct_imhit.wav", Death: "zombi/human_death_01.wav", Follow: "radio/roger.wav" );

	SkinnedModelRenderer _weapon;
	bool Terrorist => Data.Team == 1;
	int Capacity => EquipmentDrawn ? 30 : Terrorist ? 20 : 12;
	int magazine;
	string Rifle => Terrorist ? "ak47" : "rifle";

	internal override void OnModelLoaded( ModelLoader loader )
	{
		if ( !Networking.IsHost ) return;
		EquipmentDrawn = Data.HeldModel != null;
		magazine = Capacity;
	}

	internal override string[] ExtraActions => [$"ref_shoot_{Rifle}", $"ref_reload_{Rifle}", "ref_shoot_onehanded", "ref_reload_onehanded"];

	internal override void BeginAttack( GameObject target )
	{
		if ( magazine == 0 )
		{
			if ( EquipmentDrawn && Data.Sidearm != null && WorldPosition.Distance( target.WorldPosition ) < 450 )
			{
				EquipmentDrawn = false;
				magazine = Capacity;
			}
			else
			{
				EquipmentDrawn = Data.HeldModel != null;
				if ( Find( EquipmentDrawn ? $"ref_reload_{Rifle}" : "ref_reload_onehanded" ) is { } reload )
				{
					PlayAction( reload );
					return;
				}
				magazine = Capacity;
			}
		}
		var clip = Find( EquipmentDrawn ? $"ref_shoot_{Rifle}" : "ref_shoot_onehanded" );
		AttackWith( target, clip, cooldown: EquipmentDrawn ? 0.12f : 0.24f );
	}

	internal override void FinishAction( string name )
	{
		if ( name.StartsWith( "ref_reload_" ) ) magazine = Capacity;
		base.FinishAction( name );
	}

	internal override void IdleMovement()
	{
		if ( !Movement.IsValid() || NextWander > 0 ) return;
		NextWander = Game.Random.Float( 4, 8 );
		var direction = Rotation.FromYaw( Game.Random.Float( 0, 360 ) ).Forward;
		MoveToward( WorldPosition + direction * 200, 12, 0.55f );
		if ( Game.Random.Int( 0, 3 ) == 0 ) IdleSound();
	}

	internal override void OnFollowStarted() => Speak( Sounds.Follow );

	internal override float FollowDistance => 96;

	internal override bool FollowLeader()
	{
		const float clearance = 40;
		if ( IsLiveTarget( Leader ) && WorldPosition.DistanceSquared( Leader.WorldPosition ) <= clearance * clearance )
		{
			// Step sideways on the side opposite the owner.
			var left = Rotation.FromYaw( WorldRotation.Yaw() ).Left;
			var side = left.Dot( Leader.WorldPosition - WorldPosition ) >= 0 ? -left : left;
			return MoveToward( WorldPosition + side * clearance, 0, faceTarget: Leader );
		}
		return base.FollowLeader();
	}

	internal override void FireBullet( GameObject target, Vector3 origin, Vector3 end )
	{
		if ( magazine <= 0 ) return;
		magazine--;
		var amount = EquipmentDrawn ? Definition.Damage : Terrorist ? 25 : 34;
		var shot = EquipmentDrawn ? (Terrorist ? "ak47-1" : "m4a1_unsil-1") : (Terrorist ? "glock18-1" : "usp_unsil-1");
		TraceBullet( origin, (end - origin).Normal, amount, Definition.Range, tracerFrequency: 0 );
		PlayGunshot( $"weapons/{shot}.wav", origin );
	}

	internal override void ApplyEquipment()
	{
		var path = EquipmentDrawn ? Data.HeldModel : Data.Sidearm;
		if ( path == null ) return;
		var model = Model.Load( $"mount://csnz/{path}.vmdl" );
		if ( !model.IsValid() || model.IsError ) return;
		if ( !_weapon.IsValid() )
		{
			var gun = new GameObject( Renderer.GameObject, true, "Weapon" ) { NetworkMode = NetworkMode.Never };
			_weapon = gun.AddComponent<SkinnedModelRenderer>();
		}
		_weapon.Model = model;
		_weapon.BoneMergeTarget = Renderer;
	}

	protected override Relationship GetFallbackRelationship( GameObject other )
	{
		if ( other.GetComponentInParent<Partner>() is { } partner && partner.Data is { } otherData && Data is { } self )
			return new( self.Team == otherData.Team ? Disposition.Friendly : Disposition.Hostile );
		return base.GetFallbackRelationship( other );
	}
}
