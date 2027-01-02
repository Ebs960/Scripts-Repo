# Cities on the map

A city is made of separate houses on one tile. Nothing of this is saved: it follows from the tile, the city level, the
era and what has been built.

- `CityPlan` lays out the streets, the building plots and the sites for great buildings. The same tile and planet seed always
  give the same plan. Distances are in tile radii.
- `CityKit` loads the houses of one era and culture from `Resources/City Kits`. The file is found through the name of the
  model in `CivData.cityVisuals` without its size: "Medieval Town (Western)" uses "Medieval Western". The houses keep using
  the materials of the village, town and city prefabs in that set, so those prefabs have to stay assigned.
- `CityBuildings` shows them. Every plot is measured against the ground, and land in water, in a river or on a steep slope
  stays empty. New houses rise one after the other. After a change of era or owner about one house in eight is replaced
  every turn.
- `CityFire` is the fire after a city has been taken (`City.ShowFire`). It changes nothing in the city.

Eras without models keep the houses of the newest era that has some. A civilization without any kit still shows the single
city model it has in `cityVisuals`.

## Great buildings

Set `City Landmark` on a `BuildingData` to let it appear in its city as a temple, palace or market. Everyday buildings stay at
None. A building that replaces another one takes over its kind when it has none of its own.

## Walls

Set `City Wall` on a `BuildingData` to put a wall around its city, and `City Moat` for a ditch with water. The strongest wall that
has been built is shown. `CityPlan.Ring` lays it in one of three sizes, so it moves only when the city has really outgrown it;
houses that do not fit stand outside. Streets leave through gates. Walls follow the slope of the ground and end at water.

`CityWallKit` takes the pieces from `Resources/City Walls`. Files are named kind, era and culture: `GreatStone Medieval Western`.
The newest file up to the current era is used, and the file without an era is for all the others. To use your own model, put an
FBX there under such a name with the objects `Wall`, `Tower` and `Gate`, each with a simple version called ` far`. The wall runs
along X, is centred, and looks toward +Z in Unity (-Y in Blender). Its size does not matter, only that the three pieces match. All of
them share the material `City Walls`.

## Kit files

Every object is named kind, number and source model: `House 03 Town`, `Temple 00 City`. An object with ` far` behind that name
is its simple version for a distant camera. Read/Write has to stay on, because the houses are merged into one mesh.
