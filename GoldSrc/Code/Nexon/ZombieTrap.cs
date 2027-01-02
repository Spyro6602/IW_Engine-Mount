using Sandbox.Npcs;

namespace GoldSrc.Nexon;

[Hide]
public sealed class ZombieTrap : Component
{
	[Sync( SyncFlags.FromHost )] PlayerController caught { get; set; }
	TimeUntil expires, check;

	internal static void Place( Actor owner )
	{
		if ( Sandbox.Mounting.Directory.Get( "csnz" ) is not NexonMount mount ||
			mount.FindFile( "models/zombitrap.mdl" ) is not { } path ) return;
		var model = Model.Load( $"mount://csnz/{path}.vmdl" );
		if ( !model.IsValid() || model.IsError ) return;
		var go = new GameObject( true, "Zombie Trap" ) { WorldPosition = owner.WorldPosition };
		go.AddComponent<ModelRenderer>().Model = model;
		go.AddComponent<ZombieTrap>().expires = 15;
		go.NetworkSpawn( true, null );
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost )
		{
			if ( expires <= 0 )
			{
				GameObject.Destroy();
				return;
			}
			if ( !caught.IsValid() && check <= 0 && !NpcConVars.NoTarget )
			{
				check = 0.08f;
				foreach ( var player in Scene.GetAllComponents<PlayerController>() )
				{
					if ( player.WorldPosition.DistanceSquared( WorldPosition ) > 38 * 38 || !Actor.CanTarget( player.GameObject ) ) continue;
					caught = player;
					expires = 2;
					if ( Sandbox.Mounting.Directory.Get( "csnz" ) is NexonMount mount )
						mount.NpcAudio.Emit( "zombi/zombi_trapped.wav", WorldPosition );
					break;
				}
			}
		}
		if ( caught.IsValid() && !caught.IsProxy && caught.Body.IsValid() && !NpcConVars.NoTarget )
		{
			caught.WishVelocity = Vector3.Zero;
			caught.Body.Velocity = Vector3.Zero;
		}
	}
}
