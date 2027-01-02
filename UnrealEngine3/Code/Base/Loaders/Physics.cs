namespace UnrealEngine3;

internal static partial class Physics
{
	public static void AddProp( ModelBuilder builder, Package package, int body, Span<Vector3> points, ReadOnlySpan<byte> indices, float scale )
	{
		var shapes = builder.AddBody( PropMass( points, indices ) );
		if ( body > 0 )
		{
			using var buffer = new PooledBuffer<byte>();
			var setup = package.Read( body, buffer );
			while ( setup.Property( out var key, out var value ) )
			{
				if ( !key.SequenceEqual( "AggGeom"u8 ) ) continue;
				if ( AddShapes( shapes, value, scale, out _ ) ) return;
			}
		}

		var bounds = Bounds( points );
		if ( bounds.Size.x < 0.2f || bounds.Size.y < 0.2f || bounds.Size.z < 0.2f )
			shapes.AddBox( Vector3.Max( bounds.Size * 0.5f, 0.1f ), new Transform( bounds.Center ) );
		else
			shapes.AddHull( points, simplify: PropHull );
	}

	// For hollow props, the volume of a convex envelope counts empty space.
	// Estimate the shell at 5 kg per square metre of render surface.
	static float PropMass( ReadOnlySpan<Vector3> points, ReadOnlySpan<byte> indices )
	{
		var reader = new Reader( indices );
		float area = 0;
		while ( reader.Remaining != 0 )
		{
			var a = points[reader.Short()];
			var b = points[reader.Short()];
			var c = points[reader.Short()];
			area += (b - a).Cross( c - a ).Length * 0.5f;
		}

		return Math.Max( 0.1f, area * (5f * 0.0254f * 0.0254f) );
	}

	// A render mesh can exceed the physics engine's convex face and edge limits.
	// Only simplify generated hulls. Authored convex elements are already partitioned.
	static readonly PhysicsBodyBuilder.HullSimplify PropHull = new()
	{
		Method = PhysicsBodyBuilder.SimplifyMethod.QEM,
		AngleTolerance = 0.1f,
		DistanceTolerance = 0.05f,
		MaxVerts = 32,
		MaxEdges = 90,
		MaxFaces = 60
	};

	static BBox Bounds( Span<Vector3> points )
	{
		var box = BBox.FromPositionAndSize( points[0], 0 );
		foreach ( var point in points ) box = box.AddPoint( point );
		return box;
	}

	static float Volume( Vector3 size ) => size.x * size.y * size.z;

	// Convert cubic inches to litres and use the Unreal mass power for hollow objects.
	static float Mass( float volume )
	{
		return Math.Max( 0.1f, MathF.Pow( volume * 0.016387064f, 0.75f ) );
	}

	static bool AddShapes( PhysicsBodyBuilder body, Reader geometry, float scale, out BBox bounds )
	{
		bounds = default;
		float volume = 0;
		while ( geometry.Property( out var type, out var elements ) )
		{
			int count = elements.Int();
			for ( int i = 0; i < count; i++ )
			{
				var pose = Transform.Zero;
				var size = Vector3.Zero;
				float radius = 0, length = 0;
				while ( elements.Property( out var key, out var value ) )
				{
					if ( key.SequenceEqual( "TM"u8 ) )
					{
						// UE3 serializes the four matrix rows as planes, W preceding XYZ.
						value.Skip( 4 );
						var forward = value.Vector();
						value.Skip( 20 );
						var up = value.Vector();
						value.Skip( 4 );
						pose = new Transform( value.Vector() * scale, Rotation.LookAt( forward, up ) );
					}
					else if ( key.SequenceEqual( "Radius"u8 ) ) radius = value.Float() * scale;
					else if ( key.SequenceEqual( "Length"u8 ) ) length = value.Float() * scale;
					else if ( key.SequenceEqual( "X"u8 ) ) size.x = value.Float() * scale;
					else if ( key.SequenceEqual( "Y"u8 ) ) size.y = value.Float() * scale;
					else if ( key.SequenceEqual( "Z"u8 ) ) size.z = value.Float() * scale;
					else if ( key.SequenceEqual( "VertexData"u8 ) )
					{
						using var hull = new PooledBuffer<Vector3>();
						hull.Rent( value.Int() );
						for ( int j = 0; j < hull.Span.Length; j++ ) hull.Span[j] = value.Vector() * scale;
						body.AddHull( hull.Span );
						var box = Bounds( hull.Span );
						bounds = volume == 0 ? box : bounds.AddBBox( box );
						volume += Volume( box.Size );
					}
				}

				if ( radius > 0 ) size = new Vector3( radius * 2 ) + Vector3.Up * length;
				if ( size == Vector3.Zero ) continue;
				var extent = BBox.FromPositionAndSize( Vector3.Zero, size ).Transform( pose );
				bounds = volume == 0 ? extent : bounds.AddBBox( extent );

				if ( type.SequenceEqual( "BoxElems"u8 ) )
				{
					body.AddBox( size * 0.5f, pose );
					volume += Volume( size );
				}
				else if ( type.SequenceEqual( "SphereElems"u8 ) )
				{
					body.AddSphere( new Sphere( pose.Position, radius ) );
					volume += 4f / 3f * MathF.PI * radius * radius * radius;
				}
				else if ( type.SequenceEqual( "SphylElems"u8 ) )
				{
					var half = pose.Rotation.Up * (length * 0.5f);
					body.AddCapsule( new Capsule( pose.Position - half, pose.Position + half, radius ) );
					volume += MathF.PI * radius * radius * (length + 4f / 3f * radius);
				}
			}
		}
		if ( body.Mass == 0 ) body.Mass = Mass( volume );
		return volume > 0;
	}

	static int FindAsset( Package package, int mesh, string assetName, PooledBuffer<byte> buffer )
	{
		// Several meshes have both hit detection and simulation assets.
		int best = 0, mostJoints = 0;
		for ( int i = 1; i <= package.Count; i++ )
		{
			if ( !package.Class( i ).SequenceEqual( "PhysicsAsset"u8 ) ) continue;
			if ( assetName is not null )
			{
				if ( package.ObjectName( i ).Equals( assetName, StringComparison.OrdinalIgnoreCase ) ) return i;
				continue;
			}

			var data = package.Read( i, buffer );
			int target = 0, joints = 0;
			while ( data.Property( out var key, out var value ) )
			{
				if ( key.SequenceEqual( "DefaultSkelMesh"u8 ) ) target = value.Int();
				if ( key.SequenceEqual( "ConstraintSetup"u8 ) ) joints = value.Int();
			}

			if ( target != mesh || joints <= mostJoints ) continue;
			best = i;
			mostJoints = joints;
		}
		return best;
	}

	readonly record struct Limb( int Index, Transform Bind, PhysicsBodyBuilder Body, BBox Bounds )
	{
		// A small bone can carry a joint far outside its collider. Limit the rotational
		// response at that anchor using the box inertia around its narrowest axis.
		public void ConditionInertia( Vector3 anchor )
		{
			var size = Bounds.Size;
			float longest = Math.Max( size.x, Math.Max( size.y, size.z ) );
			float moment = (size.LengthSquared - longest * longest) / 12;
			float arm = (anchor - Bounds.Center).LengthSquared;
			if ( moment > 0 ) Body.InertiaScale = Math.Max( Body.InertiaScale, arm / (2 * moment) );
		}
	}

	public static bool AddRagdoll( GameMount host, ModelBuilder builder, Package package, int mesh, Bone[] bones )
	{
		var shared = host.SharedPhysics( package.ObjectName( mesh ) );
		if ( shared.Package != null ) package = host.FindPackage( shared.Package );
		if ( package is null ) return false;

		using var buffer = new PooledBuffer<byte>();
		int asset = FindAsset( package, mesh, shared.Asset, buffer );
		if ( asset == 0 ) return false;

		var data = package.Read( asset, buffer );
		Reader bodies = default, joints = default;
		int instance = 0;
		while ( data.Property( out var key, out var value ) )
		{
			if ( key.SequenceEqual( "BodySetup"u8 ) ) bodies = value;
			if ( key.SequenceEqual( "ConstraintSetup"u8 ) ) joints = value;
			if ( key.SequenceEqual( "DefaultInstance"u8 ) ) instance = value.Int();
		}

		int count = bodies.Int(), jointCount = joints.Int();
		if ( count < 2 || jointCount < count - 1 ) return false;
		var limbs = new Dictionary<string, Limb>( count, StringComparer.OrdinalIgnoreCase );
		var bounds = new BBox[count];
		var excluded = new HashSet<(int, int)>();
		using var scratch = new PooledBuffer<byte>();
		for ( int i = 0; i < count; i++ )
		{
			var setup = package.Read( bodies.Int(), scratch );
			string name = null;
			float massScale = 1;
			Reader geometry = default;
			while ( setup.Property( out var key, out var value ) )
			{
				if ( key.SequenceEqual( "BoneName"u8 ) ) name = value.Name();
				if ( key.SequenceEqual( "MassScale"u8 ) ) massScale = value.Float();
				if ( key.SequenceEqual( "AggGeom"u8 ) ) geometry = value;
			}

			var bone = FindBone( bones, name );
			if ( bone.Name == null ) throw new InvalidDataException( $"Missing physics bone {name}" );
			var body = builder.AddBody( boneName: bone.Name ).SetBindPose( bone.Bind );
			if ( !AddShapes( body, geometry, host.Scale, out var box ) ) throw new InvalidDataException( $"Empty body on {name}" );
			body.Mass *= massScale;
			bounds[i] = box.Transform( bone.Bind );
			limbs.Add( name, new( i, bone.Bind, body, box ) );
		}

		for ( int i = 0; i < jointCount; i++ )
			AddJoint( builder, limbs, excluded, package.Read( joints.Int(), scratch ), host.Scale );

		if ( instance > 0 )
		{
			var settings = package.Read( instance, scratch );
			settings.SkipProperties();
			int pairs = settings.Int();
			for ( int i = 0; i < pairs; i++ )
			{
				int a = settings.Int(), b = settings.Int();
				settings.Skip( 4 );
				if ( (uint)a < count && (uint)b < count && a != b && excluded.Add( Pair( a, b ) ) )
					builder.AddCollisionExclusion( a, b );
			}
		}

		// Overlapping reference shapes must not push the assembled rig apart.
		for ( int i = 0; i < count; i++ )
			for ( int j = i + 1; j < count; j++ )
				if ( bounds[i].Overlaps( bounds[j] ) && !excluded.Contains( (i, j) ) )
					builder.AddCollisionExclusion( i, j );

		return true;
	}

	static (int, int) Pair( int a, int b ) => a < b ? (a, b) : (b, a);

	static Bone FindBone( Bone[] bones, string name )
	{
		foreach ( ref readonly var bone in bones.AsSpan() )
			if ( bone.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ) return bone;
		return default;
	}
}
