using System;
using GoldSrc.HalfLife;

namespace GoldSrc.Nexon;

public sealed partial class NexonMount
{
	// These modes use player classes and wave spawns rather than rows in the shelter table.
	void AddModeActors( MountContext context, Action<MountContext, string, string, NexonActor, int, int, Type> add,
		Action<MountContext, string, string, string, string, int, float, float> partner )
	{
		Zombie( context, "parkour", "Parkour Zombie", "speed_zombi_fun", ZombieSkill.Parkour );
		foreach ( var (model, name) in new[]
		{
			("zombi_origin", "Normal"), ("speed_zombi_origin", "Light"), ("heavy_zombi_origin", "Heavy"),
			("pc_zombi_origin", "Smoke"), ("heal_zombi_origin", "Voodoo"), ("resident_zombi_origin", "Venom Sting"),
			("boomer_zombi_origin", "Boomer"), ("deimos_zombi_origin", "Deimos")
		} )
		{
			var skill = model switch
			{
				"zombi_origin" => ZombieSkill.Rage, "deimos_zombi_origin" => ZombieSkill.Shock,
				_ => ScenarioZombie.SkillFor( model, 0 )
			};
			Zombie( context, $"infection_{model}", $"{name} Zombie (Infection)", model, skill );
		}

		foreach ( var (skin, team) in new[] { ("urban", 2), ("gign", 2), ("terror", 1), ("leet", 1) } )
		{
			var path = $"models/player/{skin}/{skin}.mdl";
			if ( FindFile( path ) is { } model )
				partner( context, $"infection_{skin}", model, path, $"{skin.ToTitleCase()} (Infection)", team, 100, 245 );
		}

		Trooper( context, "bot_light", "Light Trooper", "mp5-1", 6, 0.5f );
		Trooper( context, "bot_heavy", "Heavy Trooper", "m249-1", 9, 0.6f );
		Trooper( context, "bot_heavy_boss", "Heavy Trooper Boss", "m249-1", 12, 0.5f );
		Trooper( context, "bot_sniper", "Sniper", "awp1", 60, 2.3f );
		Trooper( context, "bot_rocket", "Rocket Trooper", "rpg7-1", 70, 2.5f );

		foreach ( var (id, name) in new[] { ("comanche", "Comanche"), ("osprey", "Osprey"), ("osprey2", "Osprey II"), ("flydron", "Attack Drone") } )
		{
			var path = $"models/monster/{id}.mdl";
			if ( FindFile( path ) is not { } model ) continue;
			bool drone = id == "flydron";
			var def = new NpcDefinitionAttribute( $"human_{id}", path, MonsterClass.Machine, drone ? 200 : 4500,
				drone ? 18 : 60, drone ? 36 : 128, 240 )
			{
				Attack = drone ? NpcAttack.Projectile : NpcAttack.Bullet, Damage = drone ? 45 : 12, Range = 1500,
				ProjectileModel = drone ? "models/monster/dron_missile.mdl" : null, IdleSequence = "idle", Movement = NpcMovement.Flying
			};
			var sounds = drone ? new NpcSounds( Idle: "monster/dron_engine.wav", Attack: "monster/dron_missle_fire.wav", Death: "monster/dron_exp.wav" )
				: new NpcSounds( Idle: "monster/heli/idle.wav", Attack: "monster/heli/chaingun-1.wav", Death: "monster/heli/crash.wav" );
			add( context, model, $"{name} (Human Scenario)", new( def, null, drone ? 2 : 0.18f, 0, Sounds: sounds ), 0, 0,
				drone ? typeof( RocketTrooper ) : typeof( RifleTrooper ) );
		}

		foreach ( var (id, title) in new[] { ("dione", "Dione"), ("angra", "Angra"), ("titan", "Fallen Titan"), ("revenant", "Revenant") } )
		{
			var path = $"models/player/zg_{id}/zg_{id}.mdl";
			if ( FindFile( path ) is not { } model ) continue;
			var def = new NpcDefinitionAttribute( $"zg_{id}", path, MonsterClass.AlienMonster, 12000, 55, 155, 230 )
			{
				IdleSequence = "idle", Attack = NpcAttack.Melee, Damage = 40, Range = 230,
				Movement = id == "angra" ? NpcMovement.Flying : NpcMovement.Ground
			};
			add( context, model, $"{title} (Zombie Giant)", new( def, null, 1.5f, 0 ), 0, 0, typeof( ScenarioBoss ) );
		}

		foreach ( var id in new[] { "goliath", "goliath2", "comanche" } )
		{
			bool helicopter = id == "comanche";
			var path = $"models/player/zg_{(helicopter ? id : "goliath")}/zg_{id}.mdl";
			if ( FindFile( path ) is not { } model ) continue;
			var def = new NpcDefinitionAttribute( $"zg_{id}", path, MonsterClass.PlayerAlly, 2000, 45, 110, 210 )
			{
				IdleSequence = helicopter ? "idle" : "ref_aim_gun", AttackSequence = "ref_shoot_gun", StrikeEvents = [5001],
				Attack = NpcAttack.Bullet, Damage = 22, Range = 1650, Movement = helicopter ? NpcMovement.Flying : NpcMovement.Ground
			};
			add( context, model, $"{id.ToTitleCase()} (Zombie Giant)", new( def, null, 0.2f, 0, Sounds: new( Attack: "weapons/m249-1.wav" ) ), 0, 0, typeof( RifleTrooper ) );
		}

		const string phobos = "models/monster/zbs_bossl_big01.mdl";
		if ( FindFile( phobos ) is { } siege )
		{
			var def = new NpcDefinitionAttribute( "scenario_siege_phobos", phobos, MonsterClass.AlienMonster, 1000000, 55, 192, 200 )
				{ IdleSequence = "zbs_idle1", Attack = NpcAttack.Melee, Damage = 25, Range = 300 };
			add( context, siege, "Siege Type Phobos", new( def, null, 2, 800000, new Color( 0.65f, 0.35f, 1 ) ), 0, 0, typeof( ProtoPhobos ) );
		}

		void Zombie( MountContext mount, string id, string name, string appearance, ZombieSkill skill )
		{
			var path = $"models/player/{appearance}/{appearance}.mdl";
			if ( FindFile( path ) is not { } model ) return;
			var def = new NpcDefinitionAttribute( id, path, MonsterClass.AlienMonster, 350, 16, 72, skill == ZombieSkill.Parkour ? 340 : 265 )
				{ Attack = NpcAttack.Melee, Range = 75, Damage = 24, IdleSequence = "zbs_idle1", AttackSequence = "zbs_attack_walk" };
			add( mount, model, name, new( def, null, 1.2f, 0, Sounds: ScenarioZombie.Voices( appearance ), Skill: skill ), 0, 0, typeof( ScenarioZombie ) );
		}

		void Trooper( MountContext mount, string id, string name, string sound, float damage, float interval )
		{
			var path = $"models/monster/{id}.mdl";
			if ( FindFile( path ) is not { } model ) return;
			bool rockets = id == "bot_rocket";
			var def = new NpcDefinitionAttribute( $"human_{id}", path, MonsterClass.HumanMilitary, id == "bot_heavy_boss" ? 1500 : 120, 16, 72, 180 )
			{
				Attack = rockets ? NpcAttack.Projectile : NpcAttack.Bullet, Damage = damage, Range = 1600,
				ProjectileModel = rockets ? "models/rpgrocket.mdl" : null, StrikeEvents = [5001], AttackSequence = "shoot_idle", IdleSequence = "idle1"
			};
			var sounds = Partner.Radio with { Attack = $"weapons/{sound}.wav" };
			add( mount, model, $"{name} (Human Scenario)", new( def, null, interval, 0, Sounds: sounds ), 0, 0,
				rockets ? typeof( RocketTrooper ) : typeof( RifleTrooper ) );
		}
	}
}
