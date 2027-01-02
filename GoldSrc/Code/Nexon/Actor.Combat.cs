using GoldSrc.HalfLife;
using Sandbox.Npcs;

namespace GoldSrc.Nexon;

public partial class Actor
{
	internal enum Impact { Wave, Blast, Heal, Smoke, Poison }

	internal static void Disarm( PlayerController player )
	{
		var inventory = player.GetComponentInParent<BaseInventoryComponent>();
		if ( inventory?.ActiveItem is { } weapon ) inventory.Drop( weapon );
	}

	internal static bool CanTarget( GameObject victim ) => IsLiveTarget( victim )
		&& !(NpcConVars.NoTarget && victim.GetComponentInParent<PlayerController>().IsValid());

	internal void Hit( GameObject victim, Vector3 origin, float damage, string tag, float push = 0, bool disarm = false )
	{
		if ( !CanTarget( victim ) || victim.GetComponentInParent<IDamageable>() is not { } target ) return;
		var center = TargetBodyPosition( victim );
		if ( victim.GetComponentInParent<PlayerController>() is { } player )
		{
			if ( disarm ) Disarm( player );
			if ( push > 0 ) PunchPlayer( player, (center - origin).WithZ( 0 ).Normal * push + Vector3.Up * (push * 0.4f), Angles.Zero );
		}
		var hit = new DamageInfo { Damage = damage, Attacker = GameObject, Weapon = GameObject, Origin = origin, Position = center };
		hit.Tags.Add( tag );
		target.OnDamage( hit );
	}

	internal void Burst( Vector3 origin, float radius, float damage, Impact effect, float push = 0 )
	{
		ShowImpact( origin, radius, effect );
		var victims = Scene.FindInPhysics( new Sphere( origin, radius ) )
			.Select( go => go.GetComponentInParent<IDamageable>() ).OfType<Component>().Distinct().ToArray();
		foreach ( var victim in victims )
		{
			if ( !victim.IsValid() || victim.GameObject == GameObject || !CanTarget( victim.GameObject ) ) continue;
			if ( GetRelationship( victim.GameObject ).Disposition != Disposition.Hostile ) continue;
			var point = TargetBodyPosition( victim.GameObject );
			var trace = Scene.Trace.Ray( origin, point ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
			if ( trace.Hit && trace.GameObject?.Root != victim.GameObject.Root ) continue;
			Hit( victim.GameObject, origin, damage, effect == Impact.Poison ? "poison" : "blast", push );
		}
	}

	internal static void ShowImpact( Vector3 origin, float radius, Impact effect ) => BroadcastImpact( origin, radius, (byte)effect );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BroadcastImpact( Vector3 origin, float radius, byte kind )
	{
		var effect = (Impact)kind;
		if ( Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( "csnz" ) is not NexonMount mount ) return;
		switch ( effect )
		{
			case Impact.Blast:
				Blast.SpriteEffect( mount, "Explosion", "fexplo", origin, 1, 30 );
				break;
			case Impact.Smoke:
				CounterStrike.SmokeGrenadePuff.ShowCloud( mount, origin, Game.Random.Int( 0, 65535 ), 0 );
				break;
			default:
				var color = effect switch
				{
					Impact.Heal => Color.Green,
					Impact.Poison => new Color( 0.7f, 0.9f, 0.1f ),
					_ => new Color( 0.55f, 0.8f, 1 )
				};
				SonicRing.Spawn( origin, color, radius, mount, width: 28, lifetime: 0.42f );
				break;
		}
	}
}
