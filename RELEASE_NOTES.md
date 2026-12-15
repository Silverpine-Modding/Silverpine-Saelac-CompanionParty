# Companion Party 0.2.18

Party controls use Silverpine’s inventory frames, font, buttons, and item formatting. Both packs have scrollbars, gold counters, and bulk meters. Select a row to inspect the item and choose an action. The Equipment page compares current and proposed attributes before you confirm.

An old transfer button can no longer give away an item that moved to a different inventory. Lending a spare leaves its identical equipped counterpart in place. Open packs refresh after external inventory changes.

Unchanged health bars skip display updates. The party window checks capacity for the selected item, and shoppers check nearby merchants and stock with fewer repeated calculations.

## Companion Party 0.2.17

NPC Allure now adds the same single sentence Silverpine uses for player Allure. The speaker's reaction is left to the dialogue model.

## Companion Party 0.2.16

In group dialogue, a speaker can react directly to another NPC who has Allure or Pheromones. The prompt identifies the source of the attraction by name and updates when speakers change or the effect expires.

## Companion Party 0.2.15

Group dialogue now gives the speaker a named appearance section for the participants in sight. It highlights current clothing, visible native traits, and observer details authored by trait mods. Each reply can draw on the details naturally as speakers or outfits change. The section respects the NPC equipment toggle and keeps personal packs and private trait details with the wearer.

## Companion Party 0.2.14

Companions recognize racial traits from any Modding Tools provider. On Modding Tools 1.15, signed NPC modifiers affect the wearer and each provider can supply dialogue text for the speaker and observers. Mods can grant traits to individual NPCs even when they use their own character format. Existing playerSILC selections continue to work.

## Companion Party 0.2.13

Fixed an overland travel error when a follower was mid-step as the player crossed a world-tile boundary. Companion Party now waits for the game's movement to finish and verifies the follower is registered on their departure tile before teleporting them. This also applies to custom NPCs.

Queued footsteps now skip terrain handlers destroyed when the previous tile unloaded, so the game can finish the step and register the NPC normally.

## Companion Party 0.2.12

Click an item name in either pack during **Gift an item** or **Manage gear** to inspect that copy's description, stats, bulk, value, and artwork. Items with a model rotate in the preview. On narrow windows, **Back to packs** returns to the same place in the lists.

## Companion Party 0.2.11

The optional `CompanionBattleApi` lets a battle plugin take over a valid NPC or enemy attack before the world attack consumes resources. The integration exposes the recruit’s health, armor, equipped weapon, item consumption and weapon wear, and supplies a Battle orders button. Companion Party uses its existing combat routines when no provider registers.

## Companion Party 0.2.10

Residents outside the player's party follow Silverpine's normal clothing decisions in individual and group conversations. Their real equipment follows the result. Party members continue to use their equipped coverage across scenes, including when recruitment happens during a pending scene check.

## Companion Party 0.2.9

Starter linen now reaches inactive custom residents and characters awaiting slot registration. The plugin retries as names and item templates become available. Custom residents in older saves who carry only their untouched, unworn starter shirt and pants can put them on through dialogue.

## Companion Party 0.2.8

NPCs can undress and redress during normal dialogue. Their personal pack remembers the original slot of each item they take off, including custom equipment. Redressing restores the same items across save and load and respects later gear changes and returned loans.

## Companion Party 0.2.7

NPCs keep complete wish entries when the model stops before the end of its JSON reply. A reply with no usable entry leaves prior wishes in place. An explicit empty list still clears them. Recovery uses the original reply and its existing token budget.

## Companion Party 0.2.6

Skills mods can now observe completed party journeys and player-assisted revivals through `PartySkillApi.PlayerActivity`.

## Companion Party 0.2.5

Skills mods can use `PartySkillApi.Register` to grant individual recruited companions combat, recovery, and carrying bonuses. Rank changes can refresh the party immediately. Dismissing a follower or unloading a provider removes its bonuses. The README includes the supported fields and a C# integration example.

Aldric now starts with a Merchant's Green Vest and Merchant's Breeches, matching his portrait and his role as the town trader. Version 0.2.3 saves update his two garment names on load. Hammers already in his possession are kept because that version stored starter, purchased, and gifted hammers as the same item.

All ten base-game residents receive personal starting outfits based on the in-game portraits. Custom NPCs receive the player's native Linen Shirt and Linen Pants. Starter items persist like other possessions. Existing outfits, loans, and vendor stock are preserved.

NPC equipment now determines chest and waist coverage, including optional underlayers and Revealing overrides. Dialogue can describe partial coverage, and a fully uncovered NPC uses their alternate portrait or linked playerSILC map sprite where available. Changing outfits requires no model request.

**NPC equipment in dialogue** is a saved toggle in Party controls. When enabled, the model receives the speaker’s live loadout and the gear of NPCs visible in the scene. Weapon names, clothing details, and custom slot labels are attributed to the wearer.

Dialogue now reflects a companion’s injuries, active opponent, incapacitation, and recent recovery. A companion helped up by the player can acknowledge it in the scene. The plugin adds this information when Silverpine builds the next dialogue prompt, with no additional model calls.

Recruit residents through conversation, give combat orders, trade or lend equipment, and manage each companion’s personal pack and purse. Those belongings persist through dismissal, save/load, and later recruitment.

The optional Adventurers’ Guild integration lets a resident fight during a quest and receive the contract reward in their own inventory. A saved receipt prevents a second payment for the same contract. [Adventurers’ Guild releases](https://github.com/Silverpine-Modding/Silverpine-Saelac-AdventurersGuild/releases/latest)

Requires Silverpine with BepInEx 5 and Silverpine Modding Tools 1.13.0 or later. Extract the release ZIP into the game directory or place the standalone DLL in `BepInEx/plugins/CompanionParty/`. [Modding Tools releases](https://github.com/Silverpine-Modding/Silverpine-Saelac-Modding-Tools/releases/latest)
