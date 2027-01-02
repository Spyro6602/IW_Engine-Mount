using GoldSrc.HalfLife;

namespace GoldSrc.Nexon;

internal enum ZombieSkill { None, Rage, Cloak, Trap, Smoke, Heal, Shock, Dash, Pierce, Explode, Leap, Parkour }

public sealed partial class ScenarioZombie
{
	TimeUntil ready, contact, enhanced;
	GameObject victim;
	[Sync( SyncFlags.FromHost )] bool Cloaked { get; set; }
	bool faded;

	internal static ZombieSkill SkillFor( string model, int skill ) => skill switch
	{
		1 => ZombieSkill.Rage, 2 => ZombieSkill.Cloak, 3 => ZombieSkill.Trap,
		4 => ZombieSkill.Smoke, 5 => ZombieSkill.Heal, 8 => ZombieSkill.Shock,
		9 => ZombieSkill.Dash, 10 => ZombieSkill.Pierce, 11 => ZombieSkill.Explode,
		12 => ZombieSkill.Leap,
		_ => model switch
		{
			"speed_zombi_host" or "speed_zombi_origin" => ZombieSkill.Cloak,
			"heavy_zombi_host" or "heavy_zombi_origin" => ZombieSkill.Trap,
			"pc_zombi_host" or "pc_zombi_origin" => ZombieSkill.Smoke,
			"heal_zombi_host" or "heal_zombi_origin" => ZombieSkill.Heal,
			"resident_zombi_host" or "resident_zombi_origin" => ZombieSkill.Pierce,
			"boomer_zombi_host" or "boomer_zombi_origin" => ZombieSkill.Explode,
			_ => ZombieSkill.None
		}
	};

	internal static NpcSounds Voices( string model ) => model switch
	{
		"zombiedog" => new( Alert: "zombi/zombiedog_howls.wav", Pain: "zombi/zombiedog_hurt" ),
		"resident_zombi_host" or "resident_zombi_origin" => new( Pain: "zombi/resident_hurt", Death: "zombi/resident_death.wav", Attack: "zombi/resident_stab.wav" ),
		"boomer_zombi_host" or "boomer_zombi_origin" => new( Pain: "zombi/boomer_hurt", Death: "zombi/boomer_death.wav", Attack: "zombi/boomer_stab.wav" ),
		"heavy_zombi_host" or "heavy_zombi_origin" => new( Pain: "zombi/zombi_hurt_heavy_", Death: "zombi/zombi_death_heavy_", Attack: "zombi/zombi_swing_" ),
		"speed_zombi_host" or "speed_zombi_origin" or "speed_zombi_fun" => new( Idle: "zombi/zombi_female_breath.wav", Alert: "zombi/zombi_female_laugh.wav", Pain: "zombi/zombi_hurt_female_", Death: "zombi/zombi_death_female_", Attack: "zombi/zombi_swing_" ),
		_ => new( Idle: "zombi/zombi_pre_idle_", Alert: "zombi/zombi_pressure.wav", Pain: "zombi/zombi_hurt_", Death: "zombi/zombi_death_", Attack: "zombi/zombi_attack_" )
	};

	string SkillSequence => Data.Skill switch
	{
		ZombieSkill.Shock or ZombieSkill.Dash => "zbs_skill_idle",
		ZombieSkill.Pierce => "zbs_skill1_idle",
		ZombieSkill.Leap => "skill1",
		ZombieSkill.Parkour => "zbs_jump",
		_ => null
	};

	internal override void Engage( GameObject target )
	{
		if ( ready <= 0 && IsOnGround && TrySkill( target ) ) return;
		base.Engage( target );
	}

	internal override bool Pursue( Vector3 goal ) => enhanced > 0
		? MoveToward( goal, AttackRange * 0.5f, 1.6f ) : base.Pursue( goal );

	internal override void IdleMovement()
	{
		if ( Data.Skill == ZombieSkill.Heal && ready <= 0 ) HealNearby();
		base.IdleMovement();
	}

	bool TrySkill( GameObject target )
	{
		var distance = WorldPosition.Distance( target.WorldPosition );
		switch ( Data.Skill )
		{
			case ZombieSkill.None:
			case ZombieSkill.Explode:
				return false;
			case ZombieSkill.Heal:
				HealNearby();
				return false;
			case ZombieSkill.Trap:
				if ( distance > 225 ) return false;
				ZombieTrap.Place( this );
				EmitSound( "zombi/zombi_trapsetup.wav", WorldPosition );
				break;
			case ZombieSkill.Smoke:
				if ( distance > 550 ) return false;
				ShowImpact( WorldPosition + Vector3.Up * 16, 180, Impact.Smoke );
				EmitSound( "zombi/zombi_smoke.wav", WorldPosition );
				break;
			case ZombieSkill.Rage:
			case ZombieSkill.Cloak:
				Cloaked = Data.Skill == ZombieSkill.Cloak;
				enhanced = 4;
				EmitSound( Cloaked ? "zombi/zombi_female_headdown.wav" : "zombi/speedup.wav", WorldPosition );
				break;
			default:
				var range = Data.Skill switch
				{
					ZombieSkill.Pierce => 175, ZombieSkill.Shock => 620, ZombieSkill.Dash => 540, _ => 320
				};
				if ( distance > range || (distance < 80 && Data.Skill != ZombieSkill.Pierce) ||
					Find( SkillSequence ) is not { } sequence || !CanHit( target, AimAt( target ) ) ) return false;
				victim = target;
				Movement?.Stop();
				WorldRotation = Rotation.LookAt( (target.WorldPosition - WorldPosition).WithZ( 0 ).Normal );
				AttackWith( target, sequence, cooldown: 1 );
				ready = 6;
				return true;
		}
		ready = 12;
		return false;
	}

	void HealNearby()
	{
		ready = 1;
		bool healed = false;
		foreach ( var ally in Scene.GetAllComponents<Actor>() )
		{
			if ( ally == this || ally.Classification != Classification || ally.Health <= 0 || ally.Health >= ally.MaxHealth ||
				WorldPosition.DistanceSquared( ally.WorldPosition ) > 350 * 350 || !CanHit( ally.GameObject, ally.HullCenter ) ) continue;
			ally.Health = System.MathF.Min( ally.MaxHealth, ally.Health + ally.MaxHealth * 0.3f );
			healed = true;
		}
		if ( !healed ) return;
		ShowImpact( WorldPosition + Vector3.Up * 16, 350, Impact.Heal );
		EmitSound( "zombi/zombi_heal.wav", WorldPosition );
		ready = 9;
	}

	internal override void Strike()
	{
		if ( Action != SkillSequence || Action == null )
		{
			base.Strike();
			return;
		}
		if ( !CanTarget( victim ) ) return;
		var offset = (victim.WorldPosition - WorldPosition).WithZ( 0 );
		if ( Data.Skill is ZombieSkill.Shock or ZombieSkill.Pierce )
		{
			bool shock = Data.Skill == ZombieSkill.Shock;
			EmitSound( shock ? "zombi/deimos_skill_start.wav" : "zombi/resident_skill1.wav", WorldPosition );
			if ( offset.Length > (shock ? 650 : 195) || (shock && !CanHit( victim, AimAt( victim ) )) ) return;
			if ( shock )
			{
				ShowImpact( AimAt( victim ), 110, Impact.Wave );
				EmitSound( "zombi/deimos_skill_hit.wav", victim.WorldPosition );
				Hit( victim, AttackOrigin, Definition.Damage, "shock", 150, true );
			}
			else Pierce( victim );
			return;
		}
		bool dash = Data.Skill == ZombieSkill.Dash;
		if ( dash ) EmitSound( "zombi/boss_dash.wav", WorldPosition );
		contact = 0.85f;
		Launch( offset.Normal * (dash ? 900 : 510) + Vector3.Up * (dash ? 85 : 245) );
	}

	// One sting can pass through several actors but stops at solid cover.
	void Pierce( GameObject target )
	{
		var start = AttackOrigin;
		var end = start + (TargetHullCenter( target ) - start).Normal * 195;
		var hits = Scene.Trace.Sphere( 8, start, end ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).RunAll();
		var struck = new HashSet<GameObject>();
		foreach ( var hit in hits.OrderBy( hit => hit.Fraction ) )
		{
			if ( hit.GameObject?.GetComponentInParent<IDamageable>() is not Component actor ) break;
			if ( !struck.Add( actor.GameObject ) || GetDisposition( actor.GameObject ) != Sandbox.Npcs.Disposition.Hostile ) continue;
			Hit( actor.GameObject, start, Definition.Damage, "slash" );
		}
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Health <= 0 || !Renderer.IsValid() ) return;
		if ( Networking.IsHost )
		{
			if ( Cloaked && enhanced <= 0 ) Cloaked = false;
			if ( contact > 0 && CanTarget( victim ) && HullCenter.DistanceSquared( TargetHullCenter( victim ) ) < 76 * 76 && CanHit( victim, AimAt( victim ) ) )
			{
				contact = 0;
				Hit( victim, AttackOrigin, Definition.Damage, "melee", Data.Skill == ZombieSkill.Dash ? 420 : 100 );
			}
		}
		if ( faded == Cloaked ) return;
		faded = Cloaked;
		HalfLife.Gib.SetFadeEnabled( Renderer, faded );
		Renderer.Tint = Renderer.Tint.WithAlpha( faded ? 0.13f : 1 );
	}

	protected override void OnDeath( IDamageable.DeathEvent death )
	{
		if ( Data.Skill == ZombieSkill.Explode && Networking.IsHost )
		{
			EmitSound( "zombi/boomer_skill.wav", HullCenter );
			Burst( HullCenter, 175, Definition.Damage * 2, Impact.Blast, 330 );
		}
		base.OnDeath( death );
	}
}
