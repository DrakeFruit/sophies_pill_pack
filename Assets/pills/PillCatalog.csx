using System.Collections.Generic;

/// <summary>
/// The pills shipped with the pack. New pills go here:
/// describe the puppet, stats and clips - the framework does the rest.
/// </summary>
public static class PillCatalog
{
	public static PillDefinition[] Build()
	{
		var pills = new List<PillDefinition>();

		// The Sandbox Scientist NPC: health 20, walks at 85, never sprints, can't jump or duck.
		// Same citizen model, animation graph and Professor outfit as scientist.prefab - under the player's control.
		pills.Add( new PillDefinition
		{
			Id = "scientist",
			Pack = "Half-Life",
			Name = "Scientist",
			Description = "A nervous Black Mesa scientist, under your control.",
			Icon = "science",
			PuppetPrefab = "pills/scientist_puppet.prefab",
			Health = 20f,
			WalkSpeed = 85f,
			RunSpeed = 85f,
			JumpSpeed = 0f,
			CanDuck = false,
			ThirdPerson = true,
			MorphVoice = "sounds/npc/darren/idle.sound",
			VoiceLines = new string[]
			{
				"sounds/npc/darren/idle.sound",
				"sounds/npc/darren/scared.sound",
				"sounds/npc/darren/stay.sound",
				"sounds/npc/darren/follow.sound",
				"sounds/npc/darren/stuck.sound",
			},
		} );

		// Classic headcrab from Garry's Mod's mounted Half-Life 2 content.
		pills.Add( new PillDefinition
		{
			Id = "headcrab",
			Pack = "Half-Life",
			Name = "Headcrab",
			Description = "A classic headcrab. Low to the ground, quick, and squishy.",
			Icon = "pest_control",
			ModelPath = "mount://gmod/models/headcrabclassic.mdl.vmdl",
			RequiredMount = "gmod",
			Health = 10f,
			WalkSpeed = 110f,
			RunSpeed = 260f,
			JumpSpeed = 420f,
			BodyHeight = 24f,
			BodyRadius = 12f,
			ThirdPerson = true,
			IdleClip = "Idle01",
			MoveClip = "Run1",
			MoveClipSpeed = 200f,
		} );

		return pills.ToArray();
	}
}
