using System;
using System.Collections.Generic;

namespace GP06
{
    public sealed partial class Plugin
    {
        // A cloned loadout or socket name does not identify an approved host.
        static readonly HashSet<UnitDefinition> registered=new HashSet<UnitDefinition>();

        static bool Canonical(UnitDefinition def)
        {
            UnitDefinition live;
            return def && def.unitPrefab && !String.IsNullOrWhiteSpace(def.jsonKey) &&
                Encyclopedia.Lookup!=null && Encyclopedia.Lookup.TryGetValue(def.jsonKey,out live) && live==def;
        }
        static bool Approved(Aircraft aircraft,HardpointSet set,WeaponMount choice)
        {
            return aircraft && registered.Contains(aircraft.definition) && Canonical(aircraft.definition) &&
                Fits(aircraft.definition,set) && set.weaponOptions.Contains(choice) &&
                (choice!=aft || ReverseStation(set));
        }
    }
}
