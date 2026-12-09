using ImageMagick;
using ImgMeta.Core;

namespace ImgMeta.Tests;

[TestClass]
public class InputAndOutputTests
{
    private static string Tree()
    {
        var root = Samples.TempDir();
        Directory.CreateDirectory(Path.Combine(root, "sub"));
        Directory.CreateDirectory(Path.Combine(root, "notags"));
        File.WriteAllBytes(Path.Combine(root, "a.png"), Samples.Png());
        File.WriteAllBytes(Path.Combine(root, "sub", "b.jpg"), Samples.Jpeg());
        File.WriteAllText(Path.Combine(root, "sub", "c.txt"), "x");
        File.WriteAllBytes(Path.Combine(root, "notags", "old.png"), Samples.Png());
        return root;
    }

    [TestMethod]
    public void Collect_Recursive_FiltersExtensionsAndExcludesOutputFolder()
    {
        var root = Tree();
        var names = InputCollector.Collect([root], true, false, null).Select(i => Path.GetRelativePath(root, i.Path)).ToArray();
        CollectionAssert.AreEqual(new[] { "a.png", Path.Combine("sub", "b.jpg") }, names);

        var flat = InputCollector.Collect([root], false, false, null).Select(i => Path.GetFileName(i.Path)).ToArray();
        CollectionAssert.AreEqual(new[] { "a.png" }, flat);
    }

    [TestMethod]
    public void Collect_InPlace_DoesNotExcludeNotagsFolder()
    {
        var root = Tree();
        Assert.AreEqual(3, InputCollector.Collect([root], true, true, null).Count);
    }

    [TestMethod]
    public void Collect_DeduplicatesFolderAndFileInsideIt_AndRejectsMissing()
    {
        var root = Tree();
        var items = InputCollector.Collect([root, Path.Combine(root, "a.png"), root], false, false, null);
        Assert.AreEqual(1, items.Count);
        Assert.ThrowsException<FileNotFoundException>(() => InputCollector.Collect([Path.Combine(root, "nope.png")], false, false, null));
    }

    [TestMethod]
    public void Planner_KeepsRelativePath_AndNumbersOnlyOnCollision()
    {
        var root = Tree();
        var planner = new OutputPlanner(false, null);
        var top = planner.Plan(new WorkItem(Path.Combine(root, "a.png"), root));
        var sub = planner.Plan(new WorkItem(Path.Combine(root, "sub", "b.jpg"), root));
        Assert.AreEqual(Path.Combine(root, "notags", "a.png"), top);
        Assert.AreEqual(Path.Combine(root, "notags", "sub", "b.jpg"), sub);

        // 같은 상대 이름이 두 번 계획되면 (2)
        var again = planner.Plan(new WorkItem(Path.Combine(root, "a.png"), root));
        Assert.AreEqual(Path.Combine(root, "notags", "a (2).png"), again);
    }

    [TestMethod]
    public void Planner_NeverReturnsTheSourcePathUnlessInPlace()
    {
        var root = Tree();
        var src = Path.Combine(root, "a.png");
        var planner = new OutputPlanner(false, root); // --out이 원본 폴더 자체
        Assert.AreNotEqual(src, planner.Plan(new WorkItem(src, root)));
        Assert.AreEqual(src, new OutputPlanner(true, null).Plan(new WorkItem(src, root)));
    }
}

[TestClass]
public class FileProcessorTests
{
    private static ProcessOptions Rm(bool inPlace = false, bool dry = false, Engine engine = Engine.Auto, bool bake = false, MetaKind kinds = MetaKind.All) =>
        new(new RemoveSpec(kinds), null, engine, bake, inPlace, dry);

    private static (string Root, string File) PngFile(byte[]? data = null)
    {
        var root = Samples.TempDir();
        var f = Path.Combine(root, "a.png");
        File.WriteAllBytes(f, data ?? Samples.Png(Samples.Text("parameters", "1girl")));
        return (root, f);
    }

    [TestMethod]
    public void DefaultMode_LeavesSourceUntouched_AndWritesToNotags()
    {
        var (root, f) = PngFile();
        var before = File.ReadAllBytes(f);
        var r = FileProcessor.Process(new WorkItem(f, root), Rm(), new OutputPlanner(false, null));

        Assert.AreEqual(FileStatus.Changed, r.Status);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(f)); // D-007: --in-place 없이는 원본 불변
        Assert.AreEqual(0, PngEditor.Inspect(File.ReadAllBytes(Path.Combine(root, "notags", "a.png"))).Count);
        Assert.AreEqual(0, Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories).Length);
    }

    [TestMethod]
    public void InPlace_OverwritesSource_AndLeavesNoTempFile()
    {
        var (root, f) = PngFile();
        var r = FileProcessor.Process(new WorkItem(f, root), Rm(inPlace: true), new OutputPlanner(true, null));
        Assert.AreEqual(FileStatus.Changed, r.Status);
        Assert.AreEqual(0, PngEditor.Inspect(File.ReadAllBytes(f)).Count);
        Assert.AreEqual(0, Directory.GetFiles(root, "*.tmp").Length);
    }

    [TestMethod]
    public void DryRun_WritesNothing()
    {
        var (root, f) = PngFile();
        var before = File.ReadAllBytes(f);
        var r = FileProcessor.Process(new WorkItem(f, root), Rm(dry: true), new OutputPlanner(false, null));
        Assert.AreEqual(FileStatus.Changed, r.Status);
        Assert.IsFalse(Directory.Exists(Path.Combine(root, "notags")));
        CollectionAssert.AreEqual(before, File.ReadAllBytes(f));
    }

    [TestMethod]
    public void NothingToRemove_IsSkipped_AndCopiedInOutputMode()
    {
        var (root, f) = PngFile(Samples.Png());
        var r = FileProcessor.Process(new WorkItem(f, root), Rm(), new OutputPlanner(false, null));
        Assert.AreEqual(FileStatus.Skipped, r.Status);
        CollectionAssert.AreEqual(File.ReadAllBytes(f), File.ReadAllBytes(Path.Combine(root, "notags", "a.png")));
    }

    [TestMethod]
    public void BrokenFile_Fails_WithoutMagickFallback_AndNothingIsWritten()
    {
        var good = Samples.Png(Samples.Text("parameters", "x"));
        var (root, f) = PngFile(good[..^6]); // IEND가 잘린 PNG
        var before = File.ReadAllBytes(f);

        var r = FileProcessor.Process(new WorkItem(f, root), Rm(inPlace: true), new OutputPlanner(true, null));

        Assert.AreEqual(FileStatus.Failed, r.Status); // D-005: 자동 전환 없음
        CollectionAssert.AreEqual(before, File.ReadAllBytes(f));
        Assert.AreEqual(0, Directory.GetFiles(root, "*.tmp").Length);
    }

    [TestMethod]
    public void Set_OnJpeg_Fails_AndUnsupportedFormatIsSkipped()
    {
        var root = Samples.TempDir();
        var jpg = Path.Combine(root, "a.jpg");
        File.WriteAllBytes(jpg, Samples.Jpeg());
        var set = new ProcessOptions(new RemoveSpec(MetaKind.None), [new("k", "v")], Engine.Auto, false, false, false);
        Assert.AreEqual(FileStatus.Failed, FileProcessor.Process(new WorkItem(jpg, root), set, new OutputPlanner(false, null)).Status);

        var gif = Path.Combine(root, "a.png"); // 확장자는 png지만 내용이 GIF
        File.WriteAllBytes(gif, "GIF89a"u8.ToArray());
        Assert.AreEqual(FileStatus.Skipped, FileProcessor.Process(new WorkItem(gif, root), Rm(), new OutputPlanner(false, null)).Status);
    }

    private static byte[] RealJpegWithOrientation(int orientation)
    {
        using var img = new MagickImage(MagickColors.Red, 4, 2);
        img.Orientation = (OrientationType)orientation; // Magick은 JPEG를 쓸 때 EXIF Orientation을 이 속성으로 덮어쓴다
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Orientation, (ushort)orientation);
        img.SetProfile(exif);
        return img.ToByteArray(MagickFormat.Jpeg);
    }

    [TestMethod]
    public void Binary_KeepsOrientation_Bake_RotatesAndDropsExif()
    {
        var jpg = RealJpegWithOrientation(6);
        Assert.IsTrue(JpegEditor.Inspect(jpg).Any(e => e.Kind == MetaKind.Exif), "사전 조건: 샘플에 EXIF가 있어야 한다");

        var root = Samples.TempDir();
        var f = Path.Combine(root, "a.jpg");
        File.WriteAllBytes(f, jpg);

        var binary = FileProcessor.Process(new WorkItem(f, root), Rm(kinds: MetaKind.Exif), new OutputPlanner(false, null));
        Assert.IsFalse(binary.Reencoded);
        var kept = File.ReadAllBytes(binary.Dest!);
        CollectionAssert.AreEqual(Samples.FromSos(jpg), Samples.FromSos(kept)); // 이미지 데이터 불변
        Assert.AreEqual(6 + 26, JpegEditor.Inspect(kept).Single(e => e.Kind == MetaKind.Exif).Length); // Orientation만 든 최소 EXIF
        using (var img = new MagickImage(kept)) Assert.AreEqual("6", img.GetAttribute("exif:Orientation"));

        var baked = FileProcessor.Process(new WorkItem(f, root), Rm(bake: true, kinds: MetaKind.Exif), new OutputPlanner(false, Path.Combine(root, "baked")));
        Assert.IsTrue(baked.Reencoded);
        using var rotated = new MagickImage(baked.Dest!);
        Assert.AreEqual(2u, rotated.Width); // 4x2 → 2x4
        Assert.AreEqual(4u, rotated.Height);
        Assert.AreEqual(0, JpegEditor.Inspect(File.ReadAllBytes(baked.Dest!)).Count(e => e.Kind == MetaKind.Exif));
    }

    [TestMethod]
    public void MagickEngine_ExifValues_ReadsDerivedValues()
    {
        var values = MagickEngine.ExifValues(RealJpegWithOrientation(6));
        Assert.IsTrue(values.Any(v => v.Key == "exif:Orientation"));
    }

    [TestMethod]
    public void ParametersParser_SplitsA1111Format()
    {
        var (p, n, s) = ParametersParser.Split("1girl, solo\nNegative prompt: lowres, bad\nSteps: 20, Sampler: Euler a, Seed: 1");
        Assert.AreEqual("1girl, solo", p);
        Assert.AreEqual("lowres, bad", n);
        Assert.AreEqual("Steps: 20, Sampler: Euler a, Seed: 1", s);

        var (p2, n2, s2) = ParametersParser.Split("only prompt");
        Assert.AreEqual("only prompt", p2);
        Assert.IsNull(n2);
        Assert.IsNull(s2);
    }
}
