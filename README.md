# Pill packs

Each pill is a `.pill` resource under a `pills/` folder. Add common identity, prefab, controller
overrides, and faction there. Optional pill-specific mechanics belong in the prefab as .csx components. 
You're essentially swapping out the player prefab your pill, automatically creating the necessary Sandbox components for a working player.
