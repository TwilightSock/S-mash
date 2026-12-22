namespace NeoSmash;

public enum EliminationCause
{
	Fall,
	Prop,
	PropFall,
	Rocket
}

public readonly record struct KillFeedEntry(
	string Killer,
	string Victim,
	Team VictimTeam,
	EliminationCause Cause,
	TimeUntil Expires );
