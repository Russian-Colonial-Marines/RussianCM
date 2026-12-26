# CMU projectile ricochets

Enable on a specific projectile entity under `components`. Children inherit this choice, so use leaf prototypes for selective rollout. The ammo item and gun do not determine eligibility.

```yaml
- type: CMURicochetProjectile
  maxAngle: 30
  chance: 0.35
  remaining: 1
```

The angle is measured in degrees from the plane of the surface. The default allows grazing hits up to 30 degrees. A value of 90 includes head-on impacts. Zero remaining bounces disables reflection.

The same chance is rolled independently at two stages. A failed launch roll disables surface ricochets for that projectile. Each qualifying surface contact gets a second roll before geometry is evaluated. At 0.35, 35% of shots qualify at launch and about 12.25% of all shots at a suitable wall and angle bounce on first contact. Later contacts only repeat the surface roll. Zero disables ricochets. One guarantees a bounce when geometry and budget allow. Failed rolls leave normal hit processing intact. M54C AP allows up to three bounces.

For a new surface, add the following to the entity that receives the physical hit.

```yaml
- type: CMURicochetSurface
```

BaseStructureWall and RMCBaseWallInvincibleNoIcon are material-neutral. Solid metal hulls, concrete and hard rock opt in through their material families. Use CMUBaseMaterialWallInvincible for a nonmetallic indestructible wall, CMUBaseConstructedWall for a soft variant of CMWallMetal, CMUBaseMineralWall for snow or loose mineral surfaces and CMUBaseMineableWall for clay. CMBaseWallInvincible is the metal hull branch and already reflects. Check inherited components when adding a new material.

Wood (including reinforced wood), vegetation, organic walls, snow, ice, clay, sandstone, light fabric panels and window variants have no CMU surface marker. Dedicated abilities such as RMCReflective on reflective resin remain separate. For a future shield, put the marker on a separate blocking collider while active. An inventory item alone has no collision surface. Directional block rules and equipment activation belong to the shield mechanic.

The current implementation uses convex polygon fixtures, including rectangular fixtures converted by RobustToolbox. Ambiguous corners and unsupported shapes fall back to ordinary hit processing. A predicted hit without a fixture requires exactly one solid fixture. Special reflection handlers run first. A successful surface bounce preserves shooter, IFF and speed, consumes one bounce, and skips damage to that surface. Distance-based limits still apply. Hitscan uses its own pipeline.

Each successful bounce halves current projectile damage and CMArmorPiercing. Integer piercing rounds down for positive values. For example, BulletRifle10x24mmAP starts at 30 damage and 40 piercing. After three bounces the values are 3.75 and 5 before distance and target modifiers.

The server plays one positional sound at the impact point. The default is MetalBulletImpact at -4 dB. To override it on one projectile, add the following under CMURicochetProjectile.

```yaml
  sound:
    collection: MetalBulletImpact
    params:
      volume: -4
```

Run the integration tests with a single worker on memory-constrained machines.

```powershell
dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj --filter FullyQualifiedName~CMURicochetTest -- NUnit.NumberOfTestWorkers=1
```
