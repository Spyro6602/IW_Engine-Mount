namespace UnrealEngine3;

internal static partial class Physics
{
	static void AddJoint( ModelBuilder builder, Dictionary<string, Limb> limbs, HashSet<(int, int)> excluded, Reader data, float scale )
	{
		string parent = null, child = null;
		var pivot = Vector3.Zero;
		var x1 = Vector3.Forward;
		var y1 = Vector3.Left;
		var x2 = Vector3.Forward;
		var y2 = Vector3.Left;
		bool swingLimited = false, twistLimited = false;
		float swing1 = 0, swing2 = 0, twist = 0;
		while ( data.Property( out var key, out var value ) )
		{
			if ( key.SequenceEqual( "ConstraintBone1"u8 ) ) child = value.Name();
			else if ( key.SequenceEqual( "ConstraintBone2"u8 ) ) parent = value.Name();
			else if ( key.SequenceEqual( "Pos1"u8 ) ) pivot = value.Vector() * (50 * scale); // PhysX units
			else if ( key.SequenceEqual( "PriAxis1"u8 ) ) x1 = value.Vector();
			else if ( key.SequenceEqual( "SecAxis1"u8 ) ) y1 = -value.Vector();
			else if ( key.SequenceEqual( "PriAxis2"u8 ) ) x2 = value.Vector();
			else if ( key.SequenceEqual( "SecAxis2"u8 ) ) y2 = -value.Vector();
			else if ( key.SequenceEqual( "bSwingLimited"u8 ) ) swingLimited = value.Int() != 0;
			else if ( key.SequenceEqual( "bTwistLimited"u8 ) ) twistLimited = value.Int() != 0;
			else if ( key.SequenceEqual( "Swing1LimitAngle"u8 ) ) swing1 = value.Float();
			else if ( key.SequenceEqual( "Swing2LimitAngle"u8 ) ) swing2 = value.Float();
			else if ( key.SequenceEqual( "TwistLimitAngle"u8 ) ) twist = value.Float();
		}

		var a = limbs[parent];
		var b = limbs[child];
		if ( !swingLimited ) swing1 = swing2 = 180;
		if ( !twistLimited ) twist = 180;

		// UE swing axes are Z and Y, twist is X. The engine's hinge and twist axis is Z.
		int axes = (swing1 > 0 ? 1 : 0) + (swing2 > 0 ? 1 : 0) + (twist > 0 ? 1 : 0);
		var axis = axes != 1 || twist > 0 ? Rotation.FromPitch( 90 )
			: swing2 > 0 ? Rotation.FromRoll( 90 ) : Rotation.Identity;
		var first = new Transform( a.Bind.PointToLocal( b.Bind.PointToWorld( pivot ) ), Rotation.LookAt( x2, x2.Cross( y2 ) ) * axis );
		var second = new Transform( pivot, Rotation.LookAt( x1, x1.Cross( y1 ) ) * axis );
		excluded.Add( Pair( a.Index, b.Index ) );
		a.ConditionInertia( first.Position );
		b.ConditionInertia( second.Position );
		if ( axes == 0 )
		{
			builder.AddFixedJoint( a.Index, b.Index, first, second, false );
		}
		else if ( axes == 1 )
		{
			var hinge = builder.AddHingeJoint( a.Index, b.Index, first, second, false );
			float limit = swing1 + swing2 + twist;
			if ( limit < 180 ) hinge.WithTwistLimit( -limit, limit );
		}
		else
		{
			var ball = builder.AddBallJoint( a.Index, b.Index, first, second, false );
			float swing = (swing1 + swing2) * 0.5f;
			if ( swing < 180 ) ball.WithSwingLimit( swing );
			if ( twist < 180 ) ball.WithTwistLimit( -twist, twist );
		}
	}
}
