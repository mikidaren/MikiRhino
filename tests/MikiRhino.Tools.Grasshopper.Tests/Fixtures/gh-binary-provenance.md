These fixtures were serialized by McNeel's published Grasshopper NuGet packages on .NET 8. The source definitions are repository-owned test data. No Grasshopper document was instantiated or solved.

| Fixture | Source XML | McNeel package version | SHA-256 |
| --- | --- | --- | --- |
| native-tower.gh | skills/parametric/twisted-tower/twisted-tower.ghx | 8.21.25188.17001 | e9ca72853da51d3da69fc5f843df8b4d7f5de3c1a3c6190b38dd76b12e881692 |
| native-pavilion.gh | tests/MikiRhino.Tools.Grasshopper.Tests/Fixtures/sample-pavilion.ghx | 9.0.26300.9401 | 493f4ac9b254dfc0fcf4823875cb01e1e82ccd472a5953a705e2ceafecac16e5 |

The tower fixture uses the source XML from commit `701eeae0ef46742e4990ea58e792abacfb96da01`. Restore this version with `git show 701eeae0ef46742e4990ea58e792abacfb96da01:skills/parametric/twisted-tower/twisted-tower.ghx` when reproducing its binary digest.

Reproduce in a disposable console project referencing the corresponding vendor GH_IO.dll and System.Drawing.Common. Keep those dependencies outside the solution.

```csharp
var archive = new GH_IO.Serialization.GH_Archive();
if (!archive.Deserialize_Xml(File.ReadAllText(input))) throw new InvalidDataException();
var bytes = archive.Serialize_Binary();
var verification = new GH_IO.Serialization.GH_Archive();
if (!verification.Deserialize_Binary(bytes)) throw new InvalidDataException();
File.WriteAllBytes(output, bytes);
```

GH_Archive.Serialize_Binary writes a raw DEFLATE member containing GH_Chunk.Write and GH_Item.Write records. Tests also wrap these same native chunk bytes in gzip. Neither the test nor the application implements a matching archive writer.
