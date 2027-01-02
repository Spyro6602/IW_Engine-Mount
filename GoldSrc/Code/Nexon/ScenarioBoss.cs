using GoldSrc.HalfLife;

namespace GoldSrc.Nexon;

// Encounter scripts supply the damage and range for these sequences in CSNZ.
// The devtest roster only contains dummy melee values, so use standalone attacks in Sandbox.
public sealed class ScenarioBoss : Actor
{
	enum AttackKind { Swing, Blast, Poison, Wave, Charge }
	readonly record struct Attack( string Name, AttackKind Kind, float Range, float Damage, float Contact = 0.4f );

	static readonly Attack[] Moves =
	[
		new( "zbs_attack1", AttackKind.Swing, 230, 35 ), new( "zbs_attack2", AttackKind.Swing, 240, 40 ),
		new( "attack1", AttackKind.Swing, 240, 35 ), new( "attack2", AttackKind.Swing, 240, 40 ),
		new( "attack1_1", AttackKind.Swing, 225, 40 ), new( "attack1_2", AttackKind.Swing, 225, 40 ),
		new( "zbs_attack_swing", AttackKind.Swing, 265, 35 ), new( "zbs_attack_bite", AttackKind.Swing, 235, 45 ),
		new( "zbs_attack_tentacle1", AttackKind.Wave, 550, 30 ), new( "zbs_attack_poison1", AttackKind.Poison, 950, 35 ),
		new( "zbs_attack_bomb", AttackKind.Blast, 800, 45 ), new( "zbs_attack_hole", AttackKind.Wave, 600, 35 ),
		new( "zbs_attack_storm1", AttackKind.Wave, 600, 30 ), new( "zbs_attack_lazer", AttackKind.Blast, 1000, 40 ),
		new( "zbs_fireball1", AttackKind.Blast, 900, 35 ), new( "zbs_cannon1", AttackKind.Blast, 1100, 45 ),
		new( "zbs_landmine1", AttackKind.Blast, 490, 40 ), new( "zbs_dash", AttackKind.Charge, 520, 45, 0 ),
		new( "zbs_dash_loop", AttackKind.Charge, 580, 40, 0 ), new( "zbs_skill_throw", AttackKind.Blast, 800, 35 ),
		new( "zbs_attack_gas", AttackKind.Poison, 500, 30 ), new( "zbs_attack_meteor", AttackKind.Blast, 850, 45 ),
		new( "zbs_attack_rocket", AttackKind.Blast, 950, 45 ), new( "zbs_attack_shockwave", AttackKind.Wave, 500, 35 ),
		new( "skill1", AttackKind.Wave, 650, 40, 0.59f ), new( "skill2", AttackKind.Blast, 700, 40 ),
		new( "skill4_dash_loop", AttackKind.Charge, 600, 40, 0 ), new( "dash_start", AttackKind.Charge, 600, 40, 0.35f ),
		new( "skill_poison", AttackKind.Poison, 850, 35 ), new( "skill_fireball", AttackKind.Blast, 900, 40 ),
		new( "skill_cannon_loop", AttackKind.Blast, 1100, 45 ), new( "skill_dash", AttackKind.Charge, 600, 45, 0 ),
		new( "skill_rolling", AttackKind.Charge, 560, 40, 0 )
	];

	static readonly Attack[] AirMoves =
	[
		new( "zbs_attack_fly1_poison1", AttackKind.Poison, 1000, 35 ),
		new( "zbs_attack_fly2_poison1", AttackKind.Poison, 950, 40 ),
		new( "zbs_attack_wind", AttackKind.Wave, 640, 35 ),
		new( "zbs_skill_poison", AttackKind.Poison, 950, 35 ),
		new( "zbs_skill_breath", AttackKind.Blast, 900, 40 ),
		new( "zbs_skill_wind", AttackKind.Wave, 700, 35 )
	];

	Attack[] moves;
	Attack current;
	int next;
	GameObject victim;
	TimeUntil charging;
	bool Flying => Definition.Movement == NpcMovement.Flying;
	internal override float HoverClearance => 260;
	internal override IEnumerable<StudioSequence> ExtraSequences => moves.Select( move => Find( move.Name ) );

	internal override void ConfigureSequences( ref StudioSequence idle, ref StudioSequence walk, ref StudioSequence run, ref StudioSequence attack )
	{
		base.ConfigureSequences( ref idle, ref walk, ref run, ref attack );
		moves = (Flying ? AirMoves : Moves).Where( move => Find( move.Name ) != null ).ToArray();
		if ( Flying )
		{
			idle = Find( "zbs_fly_idle" ) ?? Find( "zbs_fly2" ) ?? idle;
			run = walk = Find( "zbs_fly_f" ) ?? idle;
		}
		else if ( Find( "zbs_attack_bite" ) != null ) run = walk;
		else if ( Find( "run_f" ) is { } forward ) run = walk = forward;
	}

	internal override float AttackRange => current.Range > 0 ? current.Range : base.AttackRange;
	internal override bool Pursue( Vector3 goal ) => base.Pursue( Flying ? goal + Vector3.Up * 220 : goal );

	internal override void Engage( GameObject target )
	{
		var distance = WorldPosition.Distance( target.WorldPosition );
		for ( int i = 0; i < moves.Length; i++ )
		{
			var candidate = moves[(next + i) % moves.Length];
			if ( i == 0 || candidate.Range > current.Range ) current = candidate;
			if ( candidate.Range < distance || (candidate.Kind == AttackKind.Charge && distance < 200) ) continue;
			current = candidate;
			break;
		}
		base.Engage( target );
	}

	internal override void BeginAttack( GameObject target )
	{
		if ( moves.Length == 0 )
		{
			base.BeginAttack( target );
			return;
		}
		victim = target;
		next = (System.Array.IndexOf( moves, current ) + 1) % moves.Length;
		var direction = (target.WorldPosition - WorldPosition).WithZ( 0 );
		if ( direction.LengthSquared > 1 ) WorldRotation = Rotation.LookAt( direction );
		AttackWith( target, Find( current.Name ) );
	}

	internal override float[] StrikeTimes( StudioSequence attack ) => [attack.Duration * current.Contact];

	internal override void Strike()
	{
		if ( moves.Length == 0 ) { base.Strike(); return; }
		if ( !CanTarget( victim ) ) return;
		var point = TargetBodyPosition( victim );
		if ( !CanHit( victim, point ) || AttackOrigin.Distance( point ) > current.Range + 40 ) return;
		switch ( current.Kind )
		{
			case AttackKind.Charge:
				charging = 0.8f;
				Launch( (point - WorldPosition).WithZ( 0 ).Normal * 850 + Vector3.Up * 90 );
				break;
			case AttackKind.Swing:
				Hit( victim, AttackOrigin, current.Damage, "melee", 220 );
				break;
			default:
				var effect = current.Kind == AttackKind.Poison ? Impact.Poison : current.Kind == AttackKind.Wave ? Impact.Wave : Impact.Blast;
				Burst( point, 160, current.Damage, effect, effect == Impact.Wave ? 430 : 120 );
				break;
		}
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || charging <= 0 || Health <= 0 || !CanTarget( victim ) ) return;
		if ( WorldPosition.DistanceSquared( victim.WorldPosition ) > 125 * 125 || !CanHit( victim, AimAt( victim ) ) ) return;
		charging = 0;
		Hit( victim, AttackOrigin, current.Damage, "melee", 480 );
	}
}
