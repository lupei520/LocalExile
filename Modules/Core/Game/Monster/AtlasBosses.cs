using System.Runtime.CompilerServices;
using GameServer.Core.Diagnostics;
using GameServer.Core.Projectiles;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static Game;

/// <summary>
/// The Atlas pinnacle bosses: the Shaper and the Elder (WorldAreas MapWorldsShapersRealm at level 84 and
/// MapWorldsElderArena / MapWorldsElderArenaUber at 83/84), and Sirus (AtlasExilesBoss5, the Eye of the Storm, level
/// 84). Their MonsterVarieties rows list the whole kit in GrantedEffectsKeys, but the ordinary monster AI played one of
/// those ids as a plain swing, so the bosses only auto-attacked. <see cref="ShaperFight"/>, <see cref="ElderFight"/> and
/// <see cref="SirusFight"/> play the kit instead; this class holds what all three need: which varieties they own, the
/// skill ids, the per-effect <see cref="MonsterAttack"/> (damage straight from the effect's own stat set) and the actor
/// skill list the client needs before it can play a single clip.
/// <para>Skill ids: 0x4000+ per boss, never the player's gem range (0x0103..0x0142). The client's skill manager resolves
/// an id globally, so reusing a gem id for a monster action makes it start that gem's action instead (KingInMists.cs:
/// the client crashed at the action, 0xc0000005). The three bosses get disjoint ranges (0x4000 the Shaper, 0x4010 the
/// Elder, 0x4020 Sirus) because the Shaper and the Elder stand in MapWorldsElderArenaUber together.</para>
/// <para>Art: every .ao path below was checked against the client's metadata (data/game-files.zip, the whole
/// metadata/effects/spells/monsters_effects/atlasofworldsbosses tree).</para>
/// </summary>
static class AtlasBosses
{
    internal const string Shaper = "Metadata/Monsters/AtlasBosses/TheShaperBoss";
    // The Shaper as the Uber Elder encounter brings him (MapWorldsElderArenaUber): no GrantedEffectsKeys of his own and
    // no boss bar, standing beside TheElderUber.
    internal const string ShaperUberElder = "Metadata/Monsters/AtlasBosses/TheShaperBossUberElder";
    internal const string Elder = "Metadata/Monsters/AtlasBosses/TheElder/TheElder";
    internal const string ElderUber = "Metadata/Monsters/AtlasBosses/TheElder/TheElderUber";
    // Sirus, Awakener of Worlds (AtlasExilesBoss5). The Gauntlet and the standalone arenas are the same fight; the
    // throne is the row he sits on when the arena is opened (see the phase note below), and the apparition/wild rows are
    // other encounters with kits of their own.
    internal const string Sirus = "Metadata/Monsters/AtlasExiles/AtlasExile5";
    internal const string SirusThrone = "Metadata/Monsters/AtlasExiles/AtlasExile5Throne";
    internal const string SirusGauntlet = "Metadata/Monsters/AtlasExiles/AtlasExile5Gauntlet";
    internal const string SirusStandalone = "Metadata/Monsters/AtlasExiles/AtlasExile5Standalone";
    // The Eye of the Storm's arena. The class Sirus carries the same constant, but this class's own Sirus is the
    // monster's metadata path, so the arena needs its own name here.
    internal const string SirusArena = "AtlasExilesBoss5";
    internal const string SirusStandaloneMirage = "Metadata/Monsters/AtlasExiles/AtlasExile5StandaloneMirage";

    // GrantedEffects rows (MonsterVarieties GrantedEffectsKeys; poedb names the same skills).
    internal const int ShaperMeleeEffect = 481;
    internal const int CelestialBeamEffect = 6093;
    internal const int AcceleratingProjectilesEffect = 6106;
    internal const int FlickerSlamEffect = 6091;
    internal const int RetreatEffect = 6089;
    internal const int BulletHellEffect = 6111;
    // The portal of the first threshold's phase: AtlasBossPortalWarp, whose row keeps the portal open for 25 s
    // (base_skill_effect_duration 25000) and whose clip is the rig's LongOpen.
    internal const int PortalEffect = 6090;
    internal const int BanishPlayerEffect = 6092;
    internal const int ElderMeleeEffect = 406;
    internal const int SiphonEffect = 9058;
    internal const int SlammingTentaclesEffect = 9062;
    internal const int ExpandingNovaEffect = 9066;
    internal const int DoomProjectileEffect = 9351;
    internal const int ProjectileSpellcastEffect = 9330;
    // Sirus' kit (the Orion effects): the beam blast he spams, the corridor "Die" beam, the five circle-maze blasts of
    // one sweep, the multi-beam barrage, the clone beam and the meteor arena with the ground it leaves burning. His two
    // teleports (TeleportOrion 6809, AtlasOrionTeleportToCentre 10991) are not in it: a teleport played as an action also
    // lands that action's contact, so the fight moves him and plays the clip as art instead. The standalone varieties do
    // not grant those two anyway.
    internal const int SirusBeamBlastEffect = 7008;
    internal const int SirusCorridorBlastEffect = 10948;
    internal const int SirusCircleMazeEffect = 10949;
    internal const int SirusCircleMaze2Effect = 10950;
    internal const int SirusCircleMaze3Effect = 10951;
    internal const int SirusCircleMaze4Effect = 10952;
    internal const int SirusCircleMaze5Effect = 10953;
    internal const int SirusMultiBeamEffect = 8098;
    internal const int SirusMultiBeam2Effect = 8099;
    internal const int SirusCloneBeamEffect = 7031;
    internal const int SirusMeteorEffect = 10141;
    internal const int SirusMeteorGroundEffect = 10945;
    internal const int SirusBeamBombEffect = 10973;

    // ActionTypes HASH16 & 0x3fff: the basic Move. A boss that has to close the distance walks it, like the King.
    internal const ushort MoveSkill = 0x2909;

    // BuffDefinitions: the bosses' own intermission shields (uber_shaper_immune_buff / uber_elder_immune_buff), i.e. the
    // immunity icon the client shows for that phase, not the generic cannot_be_damaged row.
    internal const ushort ShaperImmunityRow = 1028, ElderImmunityRow = 1027;
    // atlas_orion_immunity: the "Protective Shield" Sirus hides behind while his storms take the arena.
    internal const ushort SirusImmunityRow = 1464;

    const string ShaperArt = "Metadata/Effects/Spells/monsters_effects/atlasofworldsbosses/theshaper/";
    const string ElderArt = "Metadata/Effects/Spells/monsters_effects/atlasofworldsbosses/elder/";
    internal const string CelestialBeamArt = ShaperArt + "celestialbeam/rig.ao";
    internal const string ShaperShieldArt = ShaperArt + "immune_shield/immune_shield.ao";
    internal const string ShaperShieldOffArt = ShaperArt + "immune_shield/immune_shield_off.ao";
    internal const string FlickerSlamAppearArt = ShaperArt + "teleport_slam/teleport_appear.ao";
    internal const string FlickerSlamDisappearArt = ShaperArt + "teleport_slam/teleport_disappear.ao";
    internal const string FlickerSlamArt = ShaperArt + "teleport_slam/teleport_slam.ao";
    internal const string ShaperTeleportArt = ShaperArt + "instant_teleport/instant_teleport.ao";
    internal const string BulletHellCastArt = ShaperArt + "bullet_hell/cast/bullet_hell_cast.ao";
    // The portal of the phase and the burst it leaves when it closes: the Shaper's own rig, not a map portal.
    internal const string ShaperPortalArt = ShaperArt + "shaper_portal/rig.ao";
    // The portal rig's own three clips: townportal (0, loop), townportalclose (1) and townportalopen (2). Its .ao names
    // townportal as the default, so a portal object is drawn already open unless its door is told to open: the door and
    // the Shaper's portal_open clip then disagree, which is what the animation mismatch was (reported 2026-11-19).
    internal const uint ShaperPortalLoopClip = 0;
    internal const uint ShaperPortalOpenClip = 2;
    internal const string ShaperPortalCloseArt = ShaperArt + "portal_explode/explode.ao";
    // The phase lasts the skill row's 25 s and lets one summon out every five of them. The clip that opens it is the
    // rig's portal_open (44, 1500 ms).
    internal const double PortalSeconds = 25;
    // The skill's own cooldown: the portal of the rotation comes back every seventy-five seconds (the boss's table).
    internal const double PortalCooldownSeconds = 75;
    internal const double PortalClipSeconds = 1.5;
    internal const double PortalSummonSeconds = 5;
    internal const int PortalSummons = 5;
    // The clips of his own rig the portal phase drives: portal_open (44, 1500 ms) is the opening the skill's action
    // plays, and portal_hold (42, a 533 ms loop) is what he holds the portal with. The client's contact pools carry no
    // portal pool at all, so the hold is the server's to send: without it he freezes in the opening pose for the whole
    // twenty-five seconds. idle (34) puts him back when the portal closes.
    internal const uint PortalOpenClip = 44;
    internal const uint PortalHoldClip = 42;
    internal const uint IdleClip = 34;
    // The add a summon releases: GrantedEffect 3429's alternate_minion is SummonedSpecificMonsters 194, whose variety is
    // 5664 (Roaming Gloom) — the smallest thing the Shaper can let through a portal of his own.
    internal const string ShaperSummonId = "Metadata/Monsters/GuardianOfLunaris/GuardianOfLunarisGloomElemental";
    // The threshold banishment throws the player into the Shaper's memory of an old place: the Path of Endurance
    // (MapEndlessLedge2_*, in his own EndGameAtlasShaper* environments — the starry sky with the debris floating in it),
    // where the memory of an old boss waits to be beaten before the way back opens. WorldAreas names that boss per area,
    // so the boss needs no table of its own; which area he picks is the server's AI, which the client does not carry, so
    // the pool is written here. Every entry is one of the level 84 ones (the fight's own level); the comments say which
    // memory waits in each (confirmed against the original, live 2026-11-19).
    internal static readonly string[] BanishAreas =
    [
        "MapEndlessLedge2_21_", // EndGameAtlasShaperPrison: Penitentiary Incarcerator
        "MapEndlessLedge2_22", //  EndGameAtlasShaperPits: Olof, Son of the Headsman
        "MapEndlessLedge2_19", //  EndGameAtlasShaperForest: Queen of the Great Tangle
        "MapEndlessLedge2_29", //  the same
        "MapEndlessLedge2_27", //  EndGameAtlasShaperBelly: Nightmare Manifest
        "MapEndlessLedge2_25", //  EndGameAtlasShaperHouse: Tyrant
        "MapEndlessLedge2_18", //  EndGameAtlasShaperHouse: Merveil, the Reflection and the Returned
        "MapEndlessLedge2_28", //  the same
        "MapEndlessLedge2_23", //  EndGameAtlasShaperDungeon: Piety the Empyrean
        "MapEndlessLedge2_26_", // EndGameAtlasShaperDungeon: Shadow of the Vaal
        "MapEndlessLedge2_20", //  EndGameAtlasShaperSceptre: Planus, Hollow Soul
        "MapEndlessLedge2_30", //  EndGameAtlasShaperSceptre: The High Templar
    ];
    // The clip the banishment plays on him: the rig's banish (14), 1333 ms (its SpellProjectile contact is 533).
    internal const double BanishClipSeconds = 1.333;
    // When the way back opens at the latest, should the memory's boss not be placeable at all: a player is never left in
    // there with nothing to do.
    internal const double BanishTimeoutSeconds = 240;
    // The dome over the middle of the arena the barrage leaves one safe spot in: Zana's own super shield, the one whose
    // sound sits under MonsterSounds/AtlasBosses/Shaper/Zana/SuperShield, so it is the fight's own and not a guess. Its
    // mesh reaches 215.986 units from the middle (immunityshield.sm) — 19.9 cells — and its three clips are start (once,
    // 266 ms), loop (loop, 4000 ms) and end (once, 1000 ms), so like the portal it must be moved on to the loop by hand.
    internal const string SafeBubbleArt = "Metadata/Effects/Spells/Masters/ZanaPlayer/zana_nodmg_shield.ao";
    internal const double SafeBubbleRadius = 215.986 / (250.0 / 23.0);
    internal const uint SafeBubbleLoopClip = 1;
    // The chant and the ten waves it starts run their course in a little over six seconds; the dome is held for twice
    // that so it never blinks out under a player who is standing in it, and the fight closes it by hand the moment the
    // last wave is away.
    internal const double SafeBubbleSeconds = 12;
    // How far into the memory's return portal the player has to step for the way back to take him. The portal's own rig
    // stands about as wide as he is tall, so a few cells round it is walking into it.
    internal const double ReturnPortalRadius = 4;
    // The Anomaly: the grey orb that comes in from the edge of the arena, hunts the player down slowly, and bursts where
    // it catches him, leaving a vortex of cold on the ground. The orb is MonsterVarieties 5256
    // (Metadata/Monsters/Anomaly/AnomalyShaperInfluence_, the Shaper's own influence variant) and its rig is the plain
    // anomaly one: emerge (500 ms), idle loop, walk loop and the spellcast_aoe whose contact at 966 ms is the burst.
    // The vortex it leaves is the game's own ground effect for it — GroundEffects row 169 names
    // Metadata/Monsters/Anomaly/Vortex_UniqueRing.ao, played as ["loop"] and closed with its "end" clip; the rig's own
    // three clips are start (466 ms), loop (966 ms, loopnoint) and end, so like the portal the loop has to be sent by
    // hand. Its mesh reaches 205.445 units across (18.9 cells), which is the radius the burn is judged at.
    internal const string AnomalyArt = "Metadata/Monsters/Anomaly/Anomaly.ao";
    internal const uint AnomalyIdleClip = 2;
    internal const string AnomalyVortexArt = "Metadata/Monsters/Anomaly/Vortex_UniqueRing.ao";
    internal const uint AnomalyVortexStartClip = 2;
    internal const uint AnomalyVortexLoopClip = 1;
    internal const double AnomalyVortexStartSeconds = 0.466;
    // What the burn is judged at: the vortex's own mesh, 205.445 units across (18.9 cells).
    internal const double AnomalyVortexRadius = 205.445 / (250.0 / 23.0);
    // The orb's own mesh reaches 106.375 units (9.8 cells) from its middle, and it is drawn at that scale because the
    // server's effect object carries no ModelSizeMultiplier: it bursts when that surface has reached the player, which
    // is what the player sees touch him.
    internal const double AnomalyTouchRadius = 106.375 / (250.0 / 23.0);
    // How fast it hunts. Slower than a player's walk, which is the whole counterplay: lead it away, step aside, and the
    // ground it leaves is where you were — or stand and fight and it catches you.
    internal const double AnomalySpeedCells = 4.0;
    // One orb at a time, at the rate the fight's stage calls for: the player's own readings of the original (live
    // 2026-11-19) put the first stage at about one every 20 s, the second at 15 s and the third at 10 s.
    internal const double AnomalyGapStageOne = 20;
    internal const double AnomalyGapStageTwo = 15;
    internal const double AnomalyGapStageThree = 10;
    // The Shaper's own variant of the vortex lasts 8 s (StatSet 5834, base_skill_effect_duration 8000 — the sibling
    // variants of the same skill override it with infinite_skill_effect_duration), but the ground behind it stays for
    // the rest of the fight in the fight the player remembers ("a permanent white circle", live 2026-11-19), so the
    // effect is kept far longer than any fight lasts and only the arena's own cleanup takes it away.
    internal const double AnomalyVortexSeconds = 3600;
    // The orb is not on a timer in the original either: it drifts until it catches someone.
    internal const double AnomalyOrbSeconds = 3600;
    // How often a player standing in a vortex is burnt: the same tenth of a second the beam uses, so the degen reads as
    // one continuous number rather than as chunks.
    internal const double AnomalyTickSeconds = 0.1;
    internal const string ElderShieldArt = ElderArt + "immune_shield/immune_shield.ao";
    internal const string ElderShieldOffArt = ElderArt + "immune_shield/immune_shield_off.ao";
    internal const string ElderSiphonArt = ElderArt + "siphon/siphon_cone.ao";
    internal const string ElderNovaArt = ElderArt + "nova/nova.ao";
    internal const string ElderDoomArt = ElderArt + "doom/on_act/on_act.ao";
    internal const string ElderDoomHitArt = ElderArt + "doom/doom_hit/doomhit.ao";
    internal const string ElderTentaclePortalArt = ElderArt + "tentacle_portal/tentacle_portal.ao";
    internal const string ElderTentacleSlamArt = ElderArt + "tentacle_portal/slam_impact.ao";
    internal const string ElderTeleportPlayerArt = ElderArt + "teleport/player/warpslam.ao";

    const string SirusArt = "Metadata/Effects/Spells/monsters_effects/atlasexiles/orion/";
    internal const string SirusBeamBlastArt = SirusArt + "spam_beam.ao";
    internal const string SirusCorridorArt = SirusArt + "corridor_nuke.ao";
    internal const string SirusNukeBeamArt = SirusArt + "nuke_beam_blast.ao";
    internal const string SirusCarpetArt = SirusArt + "death_carpeting.ao";
    internal const string SirusTripleBeamArt = SirusArt + "triplebeam/triple_beam_01.ao";
    internal const string SirusTripleBeam2Art = SirusArt + "triplebeam/triple_beam_02.ao";
    internal const string SirusMeteorArt = SirusArt + "meteor/meteor_150.ao";
    internal const string SirusMeteorImpactArt = SirusArt + "destruction_assets/meteors/impact_medium.ao";
    internal const string SirusMeteorGroundArt = SirusArt + "destruction_assets/meteors/meteor_ground.ao";
    internal const string SirusShieldArt = SirusArt + "immunity_shield.ao";
    // No separate "shield off" .ao for Orion: the short warp-down flash plays when it drops.
    internal const string SirusShieldOffArt = SirusArt + "warp_down.ao";
    internal const string SirusTeleportArt = SirusArt + "teleporting/orion_teleport.ao";
    internal const string SirusDoomGeyserArt = SirusArt + "doom_geyser.ao";

    // Projectiles.dat rows for the shots no granted effect names (its monster_projectile_variation stat): the Shaper's
    // bullet-hell ring (375 units/s, collision radius 3) and the Elder's doom shot (600, radius 2), as Projectiles.dat
    // lists them. Speed is the row's own figure, the one ProjectileSpeed.CellsPerSecond reads.
    // Both shots pierce (the skills' own stat sets carry always_pierce): the orbs fly through the player and the nova's
    // twelve pass on. The ring's twelve are not one instant: the client's own ActionType spreads them over its +992
    // window, one every 83 ms, so a wave is a ring that grows as it turns, not a wall of twelve (sub_141BB6940).
    internal static SkillCatalog.MonsterProjectileInfo BulletHellShot { get; } =
        new("Metadata/Projectiles/ShaperBulletHellProjectile", 375, false, 3)
        { Count = 12, SpreadRadians = Math.Tau, Pierce = -1, SequentialDelay = ProjectileRuntime.Time(0.992 / 12) };
    internal static SkillCatalog.MonsterProjectileInfo DoomShot { get; } =
        new("Metadata/Projectiles/ElderProjectileDoom", 600, false, 2);
    // The accelerating projectiles: the Shaper's three celestial orbs. Projectiles.dat's ShaperProjectile starts at 5
    // units/s and the skill's own acceleration stat speeds it up; this server flies a projectile at a constant speed,
    // so the row's starting figure left the orbs standing where they were fired until they expired (live 2026-11-13).
    // 260 units/s (26 cells/s) keeps the flight longer than one snapshot, which is what makes the object exist at all:
    // a flight that ends before the next snapshot is never sent, so at 300 units/s the server drew nothing and a cast
    // showed only the client's own single orb (live 2026-11-14). Slower than this reads as orbs floating, not flying.
    // The three are fanned, not stacked: with no spread they flew one path on top of each other and read as a single orb
    // (live 2026-11-14). The ACT pool the pose comes from is the variety's SpellProjectileCold (its spellcast2 clip).
    internal static SkillCatalog.MonsterProjectileInfo AcceleratingShot { get; } =
        new("Metadata/Projectiles/ShaperProjectile", 260, false, 4)
        { Count = 3, SpreadRadians = Math.PI / 5, AnimationKey = "SpellProjectileCold", Pierce = -1 };

    // The Shaper's rig (Art/Models/Monsters/TheShaper/TheShaperBody/rig.amd), the keyframes his own clips carry. The
    // client tables hold the first contact of a pool's clip only, so the rest of a clip's keyframes come from the rig.
    // "spellcast2" (the cast of the accelerating projectiles) is 2133 ms long and throws three times: at 433, 966 and
    // 1533 ms, each from another hand. The native fires one orb per throw; the server's single release (the pool's first
    // contact) showed one orb and two empty throws (live 2026-11-14).
    internal const int ShaperProjectileCastMs = 2133;
    internal static readonly (int Ms, ContactPoint Point)[] ShaperProjectileContacts =
    [
        (433, new ContactPoint(-11.9009f, -89.007f, -153.239f)),
        (966, new ContactPoint(16.165f, -77.2798f, -153.239f)),
        (1533, new ContactPoint(9.89803f, -101.128f, -153.239f)),
    ];
    // The bullet hell's nova: the rig's "bullethell" clip (366 ms) releases it at its contact (332 ms) from the Shaper's
    // own centre (0 -0 -130); the cast before it is "bullethell_start" (3000 ms, contact 2866).
    internal const double BulletHellCastSeconds = 0.366;
    // How many novas the barrage sends after the chant's own one before the shield drops.
    internal const int BulletHellWaves = 10;
    internal static readonly MonsterRelease BulletHellRelease =
        new("bullethell", 332 / 366.0, new ContactPoint(0, 0, -130), false);
    // The flicker slam: the rig's "teleportslam_appear" (1500 ms) lands its contact at 800 ms, at the Shaper's own
    // origin (0 -0 -0), so the slam hits where he stands. The skill's own row adds 200 % to its damage
    // (active_skill_damage_+%_final 200, -50 % attack speed); its radius is not in the data at level 84.
    internal const double FlickerSlamContactSeconds = 0.8;
    // The rig's teleportslam_appear is 1500 ms long and its contact is at 800 ms: the client stretches the clip to the
    // action's time, so the contact is this fraction of it.
    internal const double FlickerSlamClipSeconds = 1.5;
    /// <summary>The slam's ring: the skill's own art. The teleport_slam mesh's box is ±226.152 world units, and a world
    /// unit is 23/250 of a cell, so the ring the client draws reaches 20.8 cells out. The damage needs to reach at least
    /// as far as the ring does, or a player standing just inside it takes nothing (reported 2026-11-18: "the radius is
    /// clearly smaller than the visual"); it is set to fifty because the ring reads larger than the mesh's own bounds
    /// in play and the slam is meant to be a wide, must-move-away area (requested 2026-11-18: "make it fifty").</summary>
    internal const double FlickerSlamRadius = 50;
    internal const double FlickerSlamDamageFactor = 3.0;
    // The whole slam the client plays for the skill's action is two clips, at their authored lengths: the Shaper sinks
    // (the rig's teleportslam_disappear, 1000 ms, its contact at 566) and then comes down (teleportslam_appear,
    // 1500 ms, its contact = the fist on the ground at 800). The action's length is their sum, so the clock the hit has
    // to follow is: vanish 1.0 s, then 0.8 s into the arrival = 1.8 s, with 0.6 s after that to stand up again. Judging
    // it at the appear clip alone hit while he was still in the air (reported 2026-11-18: "the damage still lands while
    // he raises his arms").
    internal const double FlickerSlamVanishSeconds = 1.0;
    /// <summary>The slam's whole motion: the vanish clip and the arrival clip, as the client plays them.</summary>
    internal const double FlickerSlamSeconds = FlickerSlamVanishSeconds + FlickerSlamClipSeconds;
    /// <summary>When the fist reaches the ground, from the start of that motion.</summary>
    internal const double FlickerSlamImpactSeconds = FlickerSlamVanishSeconds + FlickerSlamContactSeconds;
    /// <summary>How long he stands over the crack before the next skill. Without it the arrival is still playing when
    /// the next action arrives and the two animations overlap (reported 2026-11-18: the orb volley came straight after
    /// a slam and the two clips ran into each other).</summary>
    internal const double FlickerSlamPauseSeconds = 0.6;
    // The blink-slam's reach: he will not slam from arm's length (the melee takes that) and not from across the map.
    internal const double FlickerSlamMinRange = 6;
    internal const double FlickerSlamMaxRange = 70;
    // The Celestial Beam is a line from the Shaper to the point he aimed at; the data gives it no width, so this is the
    // development figure (cells).
    // The beam's ground is a wide straight band: this is its half-width, so the whole band is twice this. The art the
    // client draws opens into a mouth about thirty cells across, so a player standing in that light is inside the band
    // and burns (the data gives the beam no width, so the width is our figure).
    internal const double BeamWidthCells = 17.9;
    // How far the beam's band reaches along the way he aimed (cells). The client's own hit query clamps its ray at 60
    // (sub_141A1F000 in the action type), but the art the client draws for that same cast is **not** clamped: the beam
    // rig's mesh (celestialbeam.sm, y from -3135.54 to 189.271 world units) runs 3135.54 / (250/23) = 288 cells from the
    // ball at its origin, and the client draws every one of them. Judging only the first 60 of those 288 was what made
    // the band look far shorter than the beam (reported 2026-11-18: the burn stopped while the player was still standing
    // in the light), so the band is the art's own length: the damage ends where the beam visibly ends.
    internal const double BeamLengthCells = 288;
    // How far the Shaper may beam at a player (cells). The skill's own rows carry no range, so this is a development
    // figure too: without one the beam reached across the whole area.
    /// <summary>How far away he starts the beam. The skill has no range stat of its own, so this is our figure; it was
    /// thirty, and the player could not be burnt at the far end of the ray the client draws (reported 2026-11-18:
    /// "twenty-four cells is not enough, make it forty-eight"). The band itself runs to
    /// <see cref="BeamLengthCells"/>, so raising this is what puts a player far along the ray inside it at all.</summary>
    internal const double BeamRange = 48;
    // How close a player may stand and still be pelted with the accelerating orbs (cells). The skill's rows give this
    // throw no minimum range, and the record is a projectile that accelerates away from him, so at arm's length the
    // three throws landed six milliseconds after the cast and nothing flew: close in he melees or slams instead.
    internal const double OrbRange = 20;
    // The distance he tries to keep (cells). He is a ranged boss: the orbs and the beam are his damage and the melee is
    // for a player who walks into him, so he closes only to here. This is also what makes a throw a flight worth
    // watching -- the release point sits half way to the aim (ProjectileHostile's ahead clamp), so a shot from 20 cells
    // shows a ball crossing the last ten, where one from 6 shows nothing.
    internal const double CastRange = 22;

    internal static bool IsShaper(MonsterCatalog.Variety? variety) => variety?.Id is Shaper or ShaperUberElder;
    internal static bool IsElder(MonsterCatalog.Variety? variety) => variety?.Id is Elder or ElderUber;
    // AtlasExilesBoss5 is a phased arena for MapBossFights: WorldAreas lists [throne, walking], the walking row is the
    // held-back last boss, so a freshly opened arena contains only the throne. Both are Sirus and both fight: the throne
    // is the stage the player walks in on, and killing him is what forms the walking row and his four storms.
    internal static bool IsSirus(MonsterCatalog.Variety? variety) => variety?.Id is Sirus or SirusThrone or SirusGauntlet
        or SirusStandalone or SirusStandaloneMirage;

    /// <summary>Sirus seated on the throne: the arena's first stage, which casts without walking off the platform.</summary>
    internal static bool IsSirusSeated(MonsterCatalog.Variety? variety) => variety?.Id is SirusThrone;
    internal static bool IsBoss(MonsterCatalog.Variety? variety) => IsShaper(variety) || IsElder(variety) || IsSirus(variety);

    /// <summary>Whether the framework runs a fight for this boss in this area. It does not for Sirus in his own arena:
    /// the dedicated encounter (<see cref="Sirus"/>) holds his throne, his walking form and his apparition, and a
    /// framework fight beside it is a second controller on the same actors — it gave the throne, a seated stage with no
    /// granted effects of its own, a whole rotation (live 2026-11-14: 301 actions from the seated stage alone while the
    /// encounter also ran). The Gauntlet and the standalone rows are other arenas, and those it keeps.</summary>
    internal static bool FrameworkDrives(string layoutId, MonsterCatalog.Variety? variety) =>
        IsBoss(variety) && !(IsSirus(variety) && layoutId == SirusArena);

    // The effect whose row the monster's own record uses as its swing: the melee, or Sirus' beam blast (he never swings a
    // weapon). Everything else is played by the controller through ids of its own, so the ordinary swing can only ever be
    // that one skill.
    internal static int BasicEffect(MonsterCatalog.Variety variety) =>
        IsSirus(variety) ? SirusBeamBlastEffect : IsElder(variety) ? ElderMeleeEffect : ShaperMeleeEffect;

    // A melee keeps the variety's own attack time and reach; Sirus' basic skill is a spell and uses its clip's.
    internal static bool MeleeLike(MonsterCatalog.Variety variety) => !IsSirus(variety);

    // 0x4000-0x4005 the Shaper, 0x4010-0x4015 the Elder, 0x4020-0x402c Sirus: one id per effect, fixed, so an id always
    // means one clip.
    internal static readonly int[] ShaperEffects = [ShaperMeleeEffect, CelestialBeamEffect, AcceleratingProjectilesEffect,
        FlickerSlamEffect, RetreatEffect, BulletHellEffect];
    internal static readonly int[] ElderEffects = [ElderMeleeEffect, SiphonEffect, SlammingTentaclesEffect,
        ExpandingNovaEffect, DoomProjectileEffect, ProjectileSpellcastEffect];
    internal static readonly int[] SirusEffects = [SirusBeamBlastEffect, SirusCorridorBlastEffect, SirusCircleMazeEffect,
        SirusCircleMaze2Effect, SirusCircleMaze3Effect, SirusCircleMaze4Effect, SirusCircleMaze5Effect, SirusMultiBeamEffect,
        SirusMultiBeam2Effect, SirusCloneBeamEffect, SirusMeteorEffect, SirusMeteorGroundEffect, SirusBeamBombEffect];

    internal static int[] EffectsFor(MonsterCatalog.Variety variety) =>
        IsSirus(variety) ? SirusEffects : IsElder(variety) ? ElderEffects : ShaperEffects;

    /// <summary>The client's virtual stat key for a skill effect's life (skill_effect_duration, 0x168): the value is the
    /// duration in milliseconds and the client divides it by 1000 (11-skills.md).</summary>
    internal const uint VirtualEffectDurationKey = 0x168;

    /// <summary>The skill id the client's actor uses for one of the boss's effects.</summary>
    internal static ushort Skill(MonsterCatalog.Variety variety, int effect)
    {
        var effects = EffectsFor(variety);
        int index = Array.IndexOf(effects, effect);
        // An effect outside the kit keeps an id of its own rather than colliding with the basic skill's.
        return (ushort)((IsSirus(variety) ? 0x4020 : IsElder(variety) ? 0x4010 : 0x4000)
            + (index >= 0 ? index : effects.Length + 1));
    }

    /// <summary>The actor's skill list: every effect the controller can play, so that the client owns the clip a 0x1ab
    /// action names. Each record carries its own numbers (main-hand damage, the spell's virtual cast time), which the
    /// client reads to pick and play the clip; <see cref="Attack"/> supplies the same numbers to the server's hits.</summary>
    internal static IReadOnlyList<GrantedSkill>? SkillsFor(ClientState conn, MonsterCatalog.Variety variety, int level,
        MonsterAttack attack)
    {
        if (!IsBoss(variety)) return null;
        var catalog = Game.SkillsFor(conn);
        var effects = EffectsFor(variety);
        return [.. effects.Select(effect =>
        {
            var use = Attack(conn, variety, level, effect, attack);
            // The effect's own numbers as well as the swing's: the client reads the skill's duration
            // (base_skill_effect_duration) from the record, and without it the Celestial Beam's effect dies with the
            // cast instead of standing for its three seconds (the same finding as the player's Spark: a skill whose
            // duration the Gateway does not send dies on its first tick, 11-skills.md).
            // The swing's own numbers win: the effect's stats carry the row's own cast time, and the client stretches
            // the skill's animation to the record's cast time, so letting them through shortened the Shaper's cast
            // (1400 ms over the action's 2133 ms) and put the animation out of step with the shot (live 2026-11-14).
            var own = use.SkillStats();
            var keys = own.Select(s => s.Item1).ToHashSet();
            var effectStats = catalog.EffectStats(effect, level);
            var stats = own.Concat(effectStats.Where(s => !keys.Contains(s.Item1))).ToList();
            // The record's cast time is the action's own time: the client plays the clip stretched to it, and the
            // contact it sends back lands on the clip's contact fraction of it. The two numbers are one number.
            int actionMs = (int)Math.Round(ActionSeconds(conn, variety, effect, catalog) * 1000);
            foreach (string name in new[] { "base_spell_cast_time_ms", "virtual_base_spell_cast_time_ms",
                "hundred_times_casts_per_second" })
            {
                if (Stats.Key(name) is uint k) stats.RemoveAll(s => s.Item1 == k);
            }
            if (Stats.Key("base_spell_cast_time_ms") is uint ck) stats.Add((ck, actionMs));
            if (Stats.Key("virtual_base_spell_cast_time_ms") is uint vk) stats.Add((vk, actionMs));
            if (Stats.Key("hundred_times_casts_per_second") is uint hk)
                stats.Add((hk, (int)Math.Round(100_000.0 / Math.Max(1, actionMs))));
            // The client's own effect lives the skill's *virtual* duration: it reads skill_effect_duration (0x168) and
            // does not derive it from base_skill_effect_duration (the Spark died on its first tick and none was drawn
            // until the Gateway sent it, 11-skills.md). The value is the duration in milliseconds.
            if (Stats.Key("base_skill_effect_duration") is uint durationKey)
            {
                int durationMs = effectStats.Where(s => s.Item1 == durationKey).Select(s => s.Item2).FirstOrDefault();
                if (durationMs > 0) stats.Add((VirtualEffectDurationKey, durationMs));
            }
            return catalog.FindByRow(Skill(variety, effect), effect, level,
                WithBehaviourVariation(conn, effect, stats));
        }).OfType<GrantedSkill>()];
    }

    // Sirus' effects carry their spell_minimum/maximum_base_physical_damage as a fraction of the monster's own damage,
    // not as a flat hit (0.8-1.2 the beam blast, 1.6-2.4 the corridor "Die" beam, 1.2-1.8 the circle-maze blasts,
    // 1.6-2.4 the clone and multi beams, 0.8-1.2 the beam bomb; the meteor arena's row names no damage at all and its
    // meteors land like the corridor's). EffectStats rounds those fractions to whole numbers, so the row cannot be read
    // as the hit and the fraction is applied here to BaseDamage instead.
    static readonly Dictionary<int, (double Min, double Max)> SirusFractions = new()
    {
        [SirusBeamBlastEffect] = (0.8, 1.2),
        [SirusCorridorBlastEffect] = (1.6, 2.4),
        [SirusCircleMazeEffect] = (1.2, 1.8),
        [SirusCircleMaze2Effect] = (1.2, 1.8),
        [SirusCircleMaze3Effect] = (1.2, 1.8),
        [SirusCircleMaze4Effect] = (1.2, 1.8),
        [SirusCircleMaze5Effect] = (1.2, 1.8),
        [SirusCloneBeamEffect] = (1.6, 2.4),
        [SirusMultiBeamEffect] = (1.6, 2.4),
        [SirusMultiBeam2Effect] = (1.6, 2.4),
        [SirusMeteorEffect] = (1.6, 2.4),
        [SirusMeteorGroundEffect] = (0.4, 0.6),
        [SirusBeamBombEffect] = (0.8, 1.2),
    };

    /// <summary>One of Sirus' hits, as the fraction of the variety's physical damage its effect row carries.</summary>
    internal static DamagePacket SirusDamage(int effect, int min, int max)
    {
        var (low, high) = SirusFractions.GetValueOrDefault(effect, (1.0, 1.0));
        return DamagePacket.Of(DamageType.Physical,
            new DamageRange((int)Math.Floor(min * low), (int)Math.Ceiling(max * high)));
    }

    /// <summary>One of the boss's skills as the server plays it: its own damage at the area's level, its clip's cast time
    /// and reach, and — for the skills that name one — its projectile. <paramref name="swing"/> is the variety's plain
    /// attack, the source of a melee's physical damage.</summary>
    internal static MonsterAttack Attack(ClientState conn, MonsterCatalog.Variety variety, int level, int effect,
        MonsterAttack? swing = null)
    {
        var catalog = Game.SkillsFor(conn);
        var (min, max) = Monsters.BaseDamage(variety, (byte)Math.Clamp(level, 1, 100)) ?? (1, 1);
        bool melee = effect == BasicEffect(variety) && MeleeLike(variety);
        // The skill's own base hit: its spell_minimum_base_*_damage (HitDamage also reads the unprefixed names, so an
        // attack such as a slam keeps its numbers too). A slam or a melee whose stat set carries no base damage of its own
        // hits for the variety's physical damage, the way every monster's swing does. The two degen skills are the
        // exception: their whole damage is the per-minute degen DamageOverTime reads, and a physical fallback there would
        // put an invisible hit on top of the beam or the siphon.
        var damage = catalog.HitDamage(effect, level);
        if (IsSirus(variety)) damage = SirusDamage(effect, min, max);
        else if (damage.MaxTotal <= 0 && effect is not (CelestialBeamEffect or SiphonEffect))
            damage = DamagePacket.Of(DamageType.Physical, min, max);
        double seconds = melee ? Math.Max(0.3, variety.AttackMs / 1000.0) : ActionSeconds(conn, variety, effect, catalog);
        double reach = melee ? variety.AttackRange : 45;
        if (melee && swing is not null) return swing with { SkillId = Skill(variety, effect), Scripted = true };
        var projectile = ProjectileFor(conn, effect);
        return new MonsterAttack(Skill(variety, effect), seconds, reach, damage)
        {
            Spell = catalog.IsSpell(effect),
            Scripted = true,
            Ranged = projectile is not null,
            Projectile = projectile,
            // The shot leaves at the clip's own contact keyframe (the Shaper's spellcast2 throws at 20 % of its cast),
            // which is also where the client animates the throw: without this the release was the halfway default and
            // the orbs left while he was still winding up (live 2026-11-14).
            ReleaseEffect = projectile is null ? null : effect,
        };
    }

    /// <summary>The shot a skill launches: its own MonsterProjectileVariation row when the skill has one, and the
    /// Projectiles.dat row for the two that name none (the bullet-hell ring is twelve in a circle, which no skill record
    /// makes, and the doom shot is a single slow one).</summary>
    internal static SkillCatalog.MonsterProjectileInfo? ProjectileFor(ClientState conn, int effect) => effect switch
    {
        BulletHellEffect => BulletHellShot,
        AcceleratingProjectilesEffect => AcceleratingShot,
        DoomProjectileEffect => DoomShot,
        _ => Game.SkillsFor(conn).MonsterProjectile(effect),
    };

    /// <summary>
    /// How long one of the boss's skill actions runs (seconds). The client plays the skill's clip stretched to the
    /// action's time, and the skill record carries the same number as its cast time, so the two must be one value:
    /// when they differ the client animates a cast the server never meant (live 2026-11-14: the record said 2500 ms
    /// for the Celestial Beam, so the client charged 2.5 s while the server's ground burned from the first second).
    /// A skill with its own clip plays the clip whole, so its action is the clip's own length, and the record must say
    /// that: the beam's row reports 1000 ms, and with that in the record the client cut the rig's 2.5 s beam_start down
    /// to it, so the beam stood on screen from +1.5 s while the server only began to burn at +2.5 s and the last 1.8 s
    /// of the burn outlived it (live 2026-11-20, 163 frames against the frame-numbered capture).
    /// </summary>
    internal static double ActionSeconds(ClientState conn, MonsterCatalog.Variety variety, int effect,
        SkillCatalog catalog)
    {
        // Two actions are motions the fight composes out of clips rather than one clip of its own: the slam plays the
        // vanish clip and then the arrival clip (1000 + 1500 ms), and the banish plays the rig's banish (1333 ms).
        // Their rows report 2000 and 1000 ms, so a record built from the rows alone would cut both animations short -
        // the same fault the beam had. The lengths here are the ones the fight itself runs, so the record and the
        // action stay one number.
        if (ComposedSeconds(effect) is double composed) return composed;
        if (ClipFor(conn, variety, effect) is { LengthMs: > 0 } clip) return clip.LengthMs / 1000.0;
        return Math.Max(0.3, catalog.CastTimeMs(effect) / 1000.0);
    }

    /// <summary>The actions whose length is a motion the fight composes out of clips, not one clip of their own.</summary>
    internal static double? ComposedSeconds(int effect) => effect switch
    {
        FlickerSlamEffect => FlickerSlamSeconds,
        BanishPlayerEffect => BanishClipSeconds,
        _ => null,
    };

    /// The clip the client plays for one of the boss's skills, from the variety's ACT pool for the skill's animation
    /// key (client.db monster_contact_clips). Null when the variety has no pool for that key, which is most of them: the
    /// client then animates the action by itself. The clip matters because the action's attack time cuts it: the
    /// Shaper's beam clip is 2.5 s (beam_start), so the 1 s cast time its row reports stopped the beam a second in
    /// (live 2026-11-13).
    /// </summary>
    internal static SkillCatalog.MonsterClipContact? ClipFor(ClientState conn, MonsterCatalog.Variety variety, int effect) =>
        AnimationKey(effect) is { } key ? Game.SkillsFor(conn).MonsterContact(variety.Id, key, 0xffff) : null;

    /// <summary>The ACT animation key a skill plays: the key of the variety's clip pool for it, which the client reads
    /// from the skill's own action type (SpellAreaOfEffectCold is the beam's, SpellProjectileCold the projectile
    /// cast's). Null for the skills nobody has looked up a pool for.</summary>
    static string? AnimationKey(int effect) => effect switch
    {
        CelestialBeamEffect => "SpellAreaOfEffectCold",
        AcceleratingProjectilesEffect => "SpellProjectileCold",
        _ => null,
    };

    /// <summary>A degen skill's damage from its own stat set: the base fire/cold/lightning/physical/chaos
    /// <c>..._damage_to_deal_per_minute</c> over one second. The Shaper's celestial beam carries fire 5384, cold 4415 and
    /// lightning 6084 a second (323067, 264915 and 365066 a minute), the Elder's siphon 614 physical (36825 a minute);
    /// the rows are constant at every level, not per-level.
    /// </summary>
    internal static DamagePacket DamageOverTime(ClientState conn, int effect, int level)
    {
        var stats = Game.SkillsFor(conn).EffectStats(effect, level);
        int Get(string name)
        {
            if (Stats.Key(name) is not uint key) return 0;
            foreach (var (id, value) in stats) if (id == key) return value;
            return 0;
        }
        var packet = DamagePacket.Empty;
        foreach (var (type, name) in new[]
        {
            (DamageType.Physical, "base_physical_damage_to_deal_per_minute"),
            (DamageType.Fire, "base_fire_damage_to_deal_per_minute"),
            (DamageType.Cold, "base_cold_damage_to_deal_per_minute"),
            (DamageType.Lightning, "base_lightning_damage_to_deal_per_minute"),
            (DamageType.Chaos, "base_chaos_damage_to_deal_per_minute"),
        })
        {
            double perSecond = Get(name) / 60.0;
            if (perSecond < 1) continue;
            packet = packet.Add(type, new DamageRange(Math.Floor(perSecond), Math.Ceiling(perSecond)));
        }
        return packet;
    }

    /// <summary>Runs the fight of every Shaper, Elder and Sirus in this connection's instance. Called once per tick per
    /// connection, like <see cref="BrineKing.Tick"/>: the instance's runner plays the steps, a join only binds.</summary>
    internal static async Task Tick(ClientState conn)
    {
        if (!conn.PlayerSent || conn.Closed || conn.LeavingArea) return;
        List<(uint Id, SpawnedMonster Monster)> found = [];
        lock (conn.Monsters)
            foreach (var (id, monster) in conn.Monsters)
                // Sirus' arena belongs to the dedicated encounter, so a framework fight there is a second controller on
                // the same actors: it gave the throne — a seated stage with no granted effects of its own — a whole
                // rotation (live 2026-11-14: 301 actions from the seated stage while the encounter also ran). The
                // Gauntlet and the standalone rows are other arenas, so the framework keeps those.
                if (FrameworkDrives(conn.Layout.Id, monster.Variety))
                    found.Add((id, monster));
        if (found.Count == 0 && !Fights.TryGetValue(conn.Instance, out _)) return;
        foreach (var (id, monster) in found)
        {
            if (!Fights.TryGetValue(conn.Instance, out var byMonster))
                Fights.Add(conn.Instance, byMonster = new Dictionary<uint, AtlasBossFight>());
            if (!byMonster.TryGetValue(id, out var fight))
            {
                var variety = monster.Variety!;
                fight = IsSirus(variety) ? new SirusFight(id, monster, conn)
                    : IsShaper(variety) ? new ShaperFight(id, monster, conn)
                    : new ElderFight(id, monster, conn);
                byMonster[id] = fight;
                Console.WriteLine($"[gateway] {conn.Wire.Remote} 0x{id:x} {variety.Name ?? variety.Id} "
                    + $"({variety.Id}, level {monster.Level}, life {monster.MaxLife}): fight started, "
                    + $"{(IsMonsterRunner(conn) ? "its steps run here" : "another connection runs its steps")}");
            }
            await fight.Gate.WaitAsync();
            try
            {
                await fight.Bind(conn);
                if (IsMonsterRunner(conn)) await fight.Step(conn, conn.Clock.Elapsed.TotalSeconds);
            }
            catch (Exception ex)
            {
                // Guard logs an exception that escapes a tick and drops the hook; a fight that cannot step must say so.
                Console.WriteLine($"[gateway] {conn.Wire.Remote} {monster.Variety!.Id} 0x{id:x} step failed: {ServerLog.Describe(ex)}");
            }
            finally { fight.Gate.Release(); }
        }
    }

    static readonly RuleTable<InstanceState, Dictionary<uint, AtlasBossFight>> Fights = new();

    /// <summary>Stops every fight of an instance (it is unloaded): the phase gates unlock and the boss's own walk speed
    /// returns.</summary>
    internal static IDisposable CleanupOnUnload() => new Cleanup();

    sealed class Cleanup : IDisposable
    {
        public void Dispose()
        {
            foreach (var pair in Fights)
                foreach (var fight in pair.Value.Values) fight.Stop();
        }
    }
}
