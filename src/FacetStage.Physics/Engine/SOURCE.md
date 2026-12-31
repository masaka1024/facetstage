# このフォルダーの出どころ

`Core`、`Pmx`、`LICENSE`は、ユーザーが作ったMMD互換の物理エンジン（リポジトリmmd2gltf-cs-physics）からのコピーです。

- コミット: `d0ca05fbd10170f41392b4da4361bd69d6840294`
- 元の場所: `Assets/MmdPhysics/Core`、`Assets/MmdPhysics/Pmx`、`LICENSE`（Unity用の`.meta`は除いた）
- ライセンス: MIT（`LICENSE`）

**ここのファイルは、下の「元と違う所」のほかは変えません。** 直すときは元のリポジトリで直し、コピーし直して、下の表とコミットを書きかえます。テスト`Engine_IsUnchanged`が、この表と中身が同じことを確かめます。

エンジンが使うUnityの型は、`../UnityTypes.cs`に自分で書いた最小限のものです。

## ファイルのハッシュ

Gitのブロブの番号です（改行はLF）。元のリポジトリの`git ls-tree -r <コミット>`で同じ番号が出ます。

| ファイル | 番号 |
|---|---|
| `Core/Collision.cs` | `d0fbfdffd0284fa1fbb7d856dcabac18840aa317` |
| `Core/CollisionShape.cs` | `4720b195378e72159af954b63c1a311b0d7ac903` |
| `Core/Constraints.cs` | `d94d8b6df0f54e8ce3b5018a0e8c15b904b907c2` |
| `Core/MathTypes.cs` | `2bfae985048616650d503b727f75a4d64ebfdb03` |
| `Core/PhysicsWorld.cs` | `6a8f3714451e16d4a3d38d605786485a688a8cc5` |
| `Core/RigidBody.cs` | `e762eadbedc1a469d9051ed4c638433776c96f73` |
| `Core/SoftBody.cs` | `c73920293da7fe62133faaa6e1d3320018805470` |
| `Core/Transform.cs` | `565b8c64bddb3bf2fa76612d875fe314578a23fe` |
| `LICENSE` | `14b6dca8d3619e0d28c5794e4e66b10420b45eaf` |
| `Pmx/GlbPhysicsReader.cs` | `89e82dc2a0d3a18139094f1c3cce2256adb7c12a` |
| `Pmx/MiniJson.cs` | `c93928c4f5606f549d7e02dea665ec571267f7d7` |
| `Pmx/PmxPhysicsBuilder.cs` | `5e9b6e7fd46017ff19745fa2c7e7c17c07a682bd` |
| `Pmx/PmxPhysicsData.cs` | `93f68c3029d801f1cdfd6542f82205d939428ad1` |
| `Pmx/PmxReader.cs` | `3d162d8f3f371b8543782a97ab0ac822d750555c` |

## 元と違う所

作者の承認を得て、写しだけを変更しました（2026-12-26）。元のリポジトリは変えていません。コピーし直すときは、元で直っていなければ、この変更を入れ直します。

| ファイル | 元の番号 | ここの番号 |
|---|---|---|
| `Core/Collision.cs` | `d0fbfdffd0284fa1fbb7d856dcabac18840aa317` | `0e2a91b9ce1218aa7d0d837c90299698f12317b1` |

`PersistentManifold.RefreshBullet`の2行です。

| 行 | 前 | 後 |
|---|---|---|
| 120 | `float d = (worldA - worldB).Dot(cp.Normal);` | `float d = (worldB - worldA).Dot(cp.Normal);` |
| 127 | `var projected = worldA - cp.Normal * d;` | `var projected = worldA + cp.Normal * d;` |

- **理由:** 法線はAからBへ向いています。前の式では、次の計算まで残した接触点で、すき間と重なりが逆になります。そのため、重なっている点が捨てられ、離れた点が押し返していました。箱が床に0.29沈むのはこのためです。
- **一緒に切ったもの:** `PersistentManifold.SymmetricBreakingDistance`は公開の設定なので、ファイルは変えず、`../PhysicsSpace.cs`が計算の間だけ切ります。入れたままだと、荷重のかかった角の接触点が捨てられ、2行を直しても箱は沈みます。
- **直していないもの:** 古い`Refresh`（`BulletManifoldPoints`が`false`のときの処理）にも同じ誤りがあります（221〜223行）。ここでは使わないので、そのままです。
- **コメントの誤り:** `Core/Collision.cs`の19行は、法線を「B から A へ向かう」と書いていますが、実際はAからBへ向いています（同じファイルの385行と449行、`Core/PhysicsWorld.cs`の833行のとおり）。上の誤りは、ここから生まれたのかもしれません。動きには関係しないので、そのままです。
- **テスト:** `KeptContact_KnowsGapFromOverlap`、`Box_ComesToRestFlat`、`Floor_StopsBodies`。

## 引きついだテスト

`tests/FacetStage.Tests/PhysicsEngineTests.cs`にあります。元は`tools/compilecheck`（自由落下、床での静止、ジョイント、ばね、ボーン追従、組の作り直し、モデルでの安定）、`tools/diagnostics/signtest`、`glbrobust`です。サブステップは1、反復は10にしてあります。

引きつがなかったもの: 作者のモデルとPmxEditorの記録が要るもの（`bonecheck`、`hairfid`、`determinism`、`pmxverify`、`glbverify`など）、合否を出さず数字だけを出すもの（`perf`、`chainstab`、`chainbug`、`pmxextreme`など）、Unityの部分、元のリポジトリの中の写しどうしを比べる`SyncGuard`。
