# AssetBundle LoadFromFile_Internal 对齐实现计划

> **给执行代理的要求：** 实施本计划时必须使用 `superpowers:subagent-driven-development`（推荐）或 `superpowers:executing-plans`，逐项执行复选框步骤。

**目标：** 在 AssetStudio 新分支中增加一条与 Unity `UnityEngine.AssetBundle.LoadFromFile_Internal(path, crc, offset)` 对齐的读取路径，用 `crc = 0`、`offset = 0` 读取 `AssetBundle/ab_0_1860.ab`，并输出包内信息。

**架构：** 不重写 AssetStudio 现有解析器，继续复用 `FileReader -> BundleFile -> AssetsManager -> SerializedFile -> AssetBundle`。新增一个很薄的 LoadFromFile_Internal facade 处理 `path/crc/offset`，再把流交给现有解析流程；另新增一个包信息汇总模型，把 bundle header、内部 stream file、serialized file、object summary、`AssetBundle.m_Container` 映射暴露出来。

**技术栈：** C#；AssetStudio 核心库；`net6.0` 测试与 CLI；xUnit；IDA MCP；本地样本 `AssetBundle/ab_0_1860.ab`。

---

## 已确认事实

- IDA MCP 已连接，当前活动 IDB 是 `D:\Projects\FridaTools\Unzip\lib\arm64-v8a\libunity.so.i64`，模块是 `libunity.so`。
- `UnityEngine.AssetBundle::LoadFromFile_Internal` 字符串位于 `0x109329f`。
- `sub_1AD5E8` 把 `UnityEngine.AssetBundle::LoadFromFile_Internal` 注册到 `sub_1AC344`。
- 用户已更新 LoadFromFile 地址为 `sub_1AC344`，地址 `0x1AC344`。
- `sub_1AC344` 原型为 `__int64 __fastcall(__int64 path, unsigned int crc, __int64 offset)`。
- `sub_1AC344` 会转换托管 path 字符串，然后调用 `sub_5D20C4(path, crc, &offset)`。
- `sub_5D20C4` 把 `crc` 写入 loader 对象偏移 `+184`，把 `offset` 写入偏移 `+1272`，然后通过 `sub_5C9510` 启动加载。
- `sub_5C9554` 会打开文件路径，应用 offset，然后按最大 `0x20000` 字节块读取数据。
- CRC mismatch 字符串 `CRC Mismatch. Provided %x, calculated %x from data. Will not load AssetBundle '%s'` 位于 `0x11065bb`，被 `sub_5D0A84` 和 `sub_5D7D80` 引用，说明 Unity 的非零 CRC 是阻断加载的校验输入。
- 早先的 `0xD227A0` 已由用户更新为 `sub_1AC344`，不再作为 LoadFromFile 地址。
- `AssetBundle/ab_0_1860.ab` 当前是未跟踪样本文件；文件头是 `UnityFS`，bundle header version 是 `6`，Unity version 字符串以 `5.x.x` 开头。
- AssetStudio 现有代码路径：
  - `AssetStudio/FileReader.cs` 识别 `UnityFS`、`UnityWeb`、`UnityRaw`、`UnityArchive`。
  - `AssetStudio/BundleFile.cs` 读取 UnityFS header、block info、directory node、压缩块和内部 stream file。
  - `AssetStudio/AssetsManager.cs` 把 bundle 内部 assets file 载入 `SerializedFile` 并读取对象。
  - `AssetStudio/Classes/AssetBundle.cs` 读取 `m_PreloadTable` 和 `m_Container`。
  - `AssetStudioGUI/Studio.cs` 已有 GUI 层容器映射逻辑，可作为下沉到核心库的参考。

## 默认决策

- 交付物默认包含核心库 API 和 CLI JSON 输出。
- `AssetBundle/ab_0_1860.ab` 默认只作为本地验收样本，不纳入 git 提交。
- `crc = 0` 时跳过 CRC 校验；`crc != 0` 时对 offset 之后到 EOF 的数据做 CRC32，若不匹配则抛出加载错误。
- AssetStudio 不模拟 Unity 的 AssetBundle 缓存、异步加载生命周期、对象引用计数，只对齐 `path/crc/offset` 文件读取语义和包内容解析结果。

## 文件规划

- 新建 `docs/reverse/loadfromfile-internal.md`
  - 记录 IDA 环境、`sub_1AC344` 证据链、`crc/offset` 行为和被替换的旧地址。
- 新建 `AssetStudio/OffsetStream.cs`
  - 内部 stream wrapper，把原始文件从 `offset` 到 EOF 暴露为从 0 开始的流。
- 新建 `AssetStudio/Crc32.cs`
  - 内部 CRC32 helper，复用现有 `SevenZip.CRC` 表和更新逻辑。
- 新建 `AssetStudio/AssetBundleLoadOptions.cs`
  - 公共选项模型：`Path`、`Crc`、`Offset`。
- 新建 `AssetStudio/AssetBundleLoadResult.cs`
  - 公共结果模型：bundle header、stream file、serialized file、object summary、container entry。
- 新建 `AssetStudio/AssetBundleInfoReader.cs`
  - 公共入口：`ReadFromFileInternal(string path, uint crc = 0, long offset = 0)`。
- 修改 `AssetStudio/AssetsManager.cs`
  - 增加一个窄入口，接受已经准备好的 `FileReader`，复用现有 `LoadFile -> ReadAssets -> ProcessAssets` 流程。
- 新建 `AssetStudio.Tests/AssetStudio.Tests.csproj`
  - xUnit 测试项目，目标框架 `net6.0`。
- 新建 `AssetStudio.Tests/OffsetStreamTests.cs`
  - 测试 offset 语义、读取、seek 和边界。
- 新建 `AssetStudio.Tests/Crc32Tests.cs`
  - 测试标准 CRC32 向量和 stream position 恢复。
- 新建 `AssetStudio.Tests/AssetBundleInfoReaderTests.cs`
  - 测试参数校验、offset、CRC 跳过/失败、本地样本读取。
- 新建 `AssetStudioBundleInfo/AssetStudioBundleInfo.csproj`
  - CLI 项目，目标框架 `net6.0`，引用 `AssetStudio`。
- 新建 `AssetStudioBundleInfo/Program.cs`
  - 解析 bundle path、`--crc`、`--offset`，输出 JSON。
- 修改 `AssetStudio.sln`
  - 加入测试项目和 CLI 项目。

---

## Task 1：分支与基线检查

**文件：**
- 不修改源码。
- 分支：`codex/assetbundle-loadfromfile-internal`

- [ ] **Step 1：确认当前工作区**

运行：

```powershell
git status --short --branch
```

期望：

```text
## master...origin/master
?? AssetBundle/
?? docs/
```

说明：`AssetBundle/` 是用户样本输入，不要提交，除非用户明确要求。

- [ ] **Step 2：新建分支**

运行：

```powershell
git switch -c codex/assetbundle-loadfromfile-internal
```

期望：

```text
Switched to a new branch 'codex/assetbundle-loadfromfile-internal'
```

- [ ] **Step 3：还原核心库依赖**

运行：

```powershell
dotnet restore AssetStudio/AssetStudio.csproj
```

期望：restore 成功，无包解析错误。

- [ ] **Step 4：构建核心库**

运行：

```powershell
dotnet build AssetStudio/AssetStudio.csproj -f net6.0 --no-restore
```

期望：`Build succeeded.`

## Task 2：记录 IDA 逆向证据

**文件：**
- 新建 `docs/reverse/loadfromfile-internal.md`

- [ ] **Step 1：再次检查 IDA MCP**

调用 IDA MCP：

```text
mcp__ida__list_instances
mcp__ida__server_health
```

期望状态：

```text
binary: libunity.so
module: libunity.so
idb_path: D:\Projects\FridaTools\Unzip\lib\arm64-v8a\libunity.so.i64
auto_analysis_ready: true
hexrays_ready: true
```

- [ ] **Step 2：写入逆向证据文档**

创建 `docs/reverse/loadfromfile-internal.md`：

```markdown
# LoadFromFile_Internal 逆向记录

## IDA 环境
- 模块：libunity.so
- IDB：D:\Projects\FridaTools\Unzip\lib\arm64-v8a\libunity.so.i64
- Imagebase：0x0
- 自动分析：ready
- Hex-Rays：ready

## 证据链
- `UnityEngine.AssetBundle::LoadFromFile_Internal` 字符串：0x109329f
- 注册 thunk：sub_1AD5E8
- LoadFromFile 入口：sub_1AC344，地址 0x1AC344
- 入口原型：`__int64 __fastcall(__int64 path, unsigned int crc, __int64 offset)`
- path 转换：sub_1AC344 先调用 sub_15E9F4、sub_15EA88、sub_15EC00，再调用 sub_5D20C4。
- 原生 loader：sub_5D20C4(path, crc, &offset)
- crc 证据：sub_5D20C4 把第二个参数写入 loader 对象偏移 +184。
- offset 证据：sub_5D20C4 把第三个参数值写入 loader 对象偏移 +1272。
- 文件读取证据：sub_5C9510 在同步加载路径调用 sub_5C9554；sub_5C9554 打开 path，应用 offset，并以最大 0x20000 字节块读取。
- CRC 失败证据：`CRC Mismatch. Provided %x, calculated %x from data. Will not load AssetBundle '%s'` 位于 0x11065bb，被 sub_5D0A84 和 sub_5D7D80 引用。

## AssetStudio 对齐决策
- `path` 必须存在。
- `offset` 是 AssetBundle 数据起始字节偏移。
- `crc = 0` 跳过 CRC 校验。
- `crc != 0` 时，对 offset 之后到 EOF 的数据计算 CRC32；不匹配则不加载。
- 不模拟 Unity 的缓存、异步请求和生命周期，只对齐文件读取与解析输入语义。

## 地址更新
- 旧地址 `0xD227A0` 已被用户更新为 `sub_1AC344`。
```

- [ ] **Step 3：提交证据文档**

运行：

```powershell
git add docs/reverse/loadfromfile-internal.md
git commit -m "docs: record assetbundle loadfromfile evidence"
```

期望：生成主题为 `docs: record assetbundle loadfromfile evidence` 的提交。

## Task 3：OffsetStream 与 CRC32

**文件：**
- 新建 `AssetStudio/OffsetStream.cs`
- 新建 `AssetStudio/Crc32.cs`
- 新建 `AssetStudio.Tests/AssetStudio.Tests.csproj`
- 新建 `AssetStudio.Tests/OffsetStreamTests.cs`
- 新建 `AssetStudio.Tests/Crc32Tests.cs`
- 修改 `AssetStudio.sln`

- [ ] **Step 1：创建测试项目**

运行：

```powershell
dotnet new xunit -n AssetStudio.Tests -f net6.0
dotnet add AssetStudio.Tests/AssetStudio.Tests.csproj reference AssetStudio/AssetStudio.csproj
dotnet sln AssetStudio.sln add AssetStudio.Tests/AssetStudio.Tests.csproj
```

期望：测试项目创建成功，并加入 solution。

- [ ] **Step 2：写 OffsetStream 失败测试**

创建 `AssetStudio.Tests/OffsetStreamTests.cs`：

```csharp
using System.IO;
using Xunit;

namespace AssetStudio.Tests
{
    public class OffsetStreamTests
    {
        [Fact]
        public void LengthAndPositionAreRelativeToOffset()
        {
            using var inner = new MemoryStream(new byte[] { 1, 2, 3, 4, 5 });
            using var stream = new OffsetStream(inner, 2);

            Assert.Equal(3, stream.Length);
            Assert.Equal(0, stream.Position);
            Assert.Equal(3, stream.ReadByte());
            Assert.Equal(1, stream.Position);
        }

        [Fact]
        public void SeekCannotMoveBeforeExposedStart()
        {
            using var inner = new MemoryStream(new byte[] { 1, 2, 3, 4, 5 });
            using var stream = new OffsetStream(inner, 2);

            Assert.Throws<IOException>(() => stream.Seek(-1, SeekOrigin.Begin));
        }
    }
}
```

- [ ] **Step 3：写 CRC32 失败测试**

创建 `AssetStudio.Tests/Crc32Tests.cs`：

```csharp
using System.IO;
using System.Text;
using Xunit;

namespace AssetStudio.Tests
{
    public class Crc32Tests
    {
        [Fact]
        public void ComputesKnownVector()
        {
            using var stream = new MemoryStream(Encoding.ASCII.GetBytes("123456789"));

            var crc = Crc32.Compute(stream);

            Assert.Equal(0xCBF43926u, crc);
        }

        [Fact]
        public void RestoresInputPosition()
        {
            using var stream = new MemoryStream(new byte[] { 0, 1, 2, 3, 4 });
            stream.Position = 2;

            Crc32.Compute(stream);

            Assert.Equal(2, stream.Position);
        }
    }
}
```

- [ ] **Step 4：确认测试失败**

运行：

```powershell
dotnet test AssetStudio.Tests/AssetStudio.Tests.csproj -f net6.0
```

期望：因为 `OffsetStream` 和 `Crc32` 尚未实现而失败。

- [ ] **Step 5：实现 OffsetStream**

创建 `AssetStudio/OffsetStream.cs`：

```csharp
using System;
using System.IO;

namespace AssetStudio
{
    internal sealed class OffsetStream : Stream
    {
        private readonly Stream baseStream;
        private readonly long start;

        public OffsetStream(Stream baseStream, long offset)
        {
            if (baseStream == null) throw new ArgumentNullException(nameof(baseStream));
            if (!baseStream.CanSeek) throw new ArgumentException("Base stream must support seeking.", nameof(baseStream));
            if (offset < 0 || offset > baseStream.Length) throw new ArgumentOutOfRangeException(nameof(offset));

            this.baseStream = baseStream;
            start = offset;
            baseStream.Position = start;
        }

        public override bool CanRead => baseStream.CanRead;
        public override bool CanSeek => baseStream.CanSeek;
        public override bool CanWrite => false;
        public override long Length => baseStream.Length - start;

        public override long Position
        {
            get => baseStream.Position - start;
            set => Seek(value, SeekOrigin.Begin);
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return baseStream.Read(buffer, offset, count);
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            var target = origin switch
            {
                SeekOrigin.Begin => start + offset,
                SeekOrigin.Current => baseStream.Position + offset,
                SeekOrigin.End => baseStream.Length + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };

            if (target < start)
            {
                throw new IOException("Cannot seek before the AssetBundle offset.");
            }

            return baseStream.Seek(target, SeekOrigin.Begin) - start;
        }

        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
```

- [ ] **Step 6：实现 Crc32**

创建 `AssetStudio/Crc32.cs`：

```csharp
using System;
using System.IO;
using SevenZip;

namespace AssetStudio
{
    internal static class Crc32
    {
        public static uint Compute(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (!stream.CanRead) throw new ArgumentException("Stream must be readable.", nameof(stream));

            var restorePosition = stream.CanSeek ? stream.Position : -1;
            var crc = new CRC();
            var buffer = BigArrayPool<byte>.Shared.Rent(128 * 1024);

            try
            {
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    crc.Update(buffer, 0, (uint)read);
                }
                return crc.GetDigest();
            }
            finally
            {
                BigArrayPool<byte>.Shared.Return(buffer);
                if (restorePosition >= 0)
                {
                    stream.Position = restorePosition;
                }
            }
        }
    }
}
```

- [ ] **Step 7：运行测试**

运行：

```powershell
dotnet test AssetStudio.Tests/AssetStudio.Tests.csproj -f net6.0
```

期望：`OffsetStreamTests` 和 `Crc32Tests` 通过。

- [ ] **Step 8：提交**

运行：

```powershell
git add AssetStudio/OffsetStream.cs AssetStudio/Crc32.cs AssetStudio.Tests/AssetStudio.Tests.csproj AssetStudio.Tests/OffsetStreamTests.cs AssetStudio.Tests/Crc32Tests.cs AssetStudio.sln
git commit -m "feat: add offset and crc primitives"
```

期望：生成主题为 `feat: add offset and crc primitives` 的提交。

## Task 4：LoadFromFile_Internal 核心 API

**文件：**
- 新建 `AssetStudio/AssetBundleLoadOptions.cs`
- 新建 `AssetStudio/AssetBundleLoadResult.cs`
- 新建 `AssetStudio/AssetBundleInfoReader.cs`
- 修改 `AssetStudio/AssetsManager.cs`
- 新建 `AssetStudio.Tests/AssetBundleInfoReaderTests.cs`

- [ ] **Step 1：写 API 参数测试**

创建 `AssetStudio.Tests/AssetBundleInfoReaderTests.cs`：

```csharp
using System;
using System.IO;
using Xunit;

namespace AssetStudio.Tests
{
    public class AssetBundleInfoReaderTests
    {
        [Fact]
        public void RejectsMissingPath()
        {
            Assert.Throws<ArgumentException>(() => AssetBundleInfoReader.ReadFromFileInternal("", 0, 0));
        }

        [Fact]
        public void RejectsNegativeOffset()
        {
            var path = Path.GetTempFileName();
            try
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => AssetBundleInfoReader.ReadFromFileInternal(path, 0, -1));
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
```

- [ ] **Step 2：确认测试失败**

运行：

```powershell
dotnet test AssetStudio.Tests/AssetStudio.Tests.csproj -f net6.0
```

期望：因为 `AssetBundleInfoReader` 未实现而失败。

- [ ] **Step 3：实现 options 模型**

创建 `AssetStudio/AssetBundleLoadOptions.cs`：

```csharp
using System;

namespace AssetStudio
{
    public sealed class AssetBundleLoadOptions
    {
        public AssetBundleLoadOptions(string path, uint crc = 0, long offset = 0)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Path is required.", nameof(path));
            if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset), "Offset must be zero or greater.");

            Path = path;
            Crc = crc;
            Offset = offset;
        }

        public string Path { get; }
        public uint Crc { get; }
        public long Offset { get; }
    }
}
```

- [ ] **Step 4：实现 result DTO**

创建 `AssetStudio/AssetBundleLoadResult.cs`：

```csharp
using System.Collections.Generic;

namespace AssetStudio
{
    public sealed class AssetBundleLoadResult
    {
        public string SourcePath { get; internal set; }
        public uint Crc { get; internal set; }
        public long Offset { get; internal set; }
        public BundleHeaderInfo Header { get; internal set; }
        public IReadOnlyList<BundleStreamInfo> Streams { get; internal set; }
        public IReadOnlyList<SerializedFileInfo> SerializedFiles { get; internal set; }
        public IReadOnlyList<AssetObjectSummary> Objects { get; internal set; }
        public IReadOnlyList<AssetBundleContainerEntry> Containers { get; internal set; }
    }

    public sealed class BundleHeaderInfo
    {
        public string Signature { get; internal set; }
        public uint Version { get; internal set; }
        public string UnityVersion { get; internal set; }
        public string UnityRevision { get; internal set; }
        public long Size { get; internal set; }
        public uint Flags { get; internal set; }
    }

    public sealed class BundleStreamInfo
    {
        public string Path { get; internal set; }
        public string FileName { get; internal set; }
        public long Size { get; internal set; }
        public FileType FileType { get; internal set; }
    }

    public sealed class SerializedFileInfo
    {
        public string FileName { get; internal set; }
        public string UnityVersion { get; internal set; }
        public int ObjectCount { get; internal set; }
    }

    public sealed class AssetObjectSummary
    {
        public string SourceFile { get; internal set; }
        public long PathId { get; internal set; }
        public ClassIDType Type { get; internal set; }
        public string Name { get; internal set; }
        public uint ByteSize { get; internal set; }
    }

    public sealed class AssetBundleContainerEntry
    {
        public string ContainerPath { get; internal set; }
        public int PreloadIndex { get; internal set; }
        public int PreloadSize { get; internal set; }
        public long TargetPathId { get; internal set; }
        public string TargetName { get; internal set; }
        public ClassIDType? TargetType { get; internal set; }
    }
}
```

- [ ] **Step 5：给 AssetsManager 增加准备好的 FileReader 入口**

在 `AssetStudio/AssetsManager.cs` 中新增方法：

```csharp
        internal void LoadPreparedFile(FileReader reader)
        {
            importFiles.Add(reader.FullPath);
            importFilesHash.Add(reader.FileName);

            try
            {
                Progress.Reset();
                LoadFile(reader);
            }
            finally
            {
                importFiles.Clear();
                importFilesHash.Clear();
                noexistFiles.Clear();
                assetsFileListHash.Clear();
            }

            ReadAssets();
            ProcessAssets();
        }
```

- [ ] **Step 6：实现 AssetBundleInfoReader**

创建 `AssetStudio/AssetBundleInfoReader.cs`，实现内容：

```csharp
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AssetStudio
{
    public static class AssetBundleInfoReader
    {
        public static AssetBundleLoadResult ReadFromFileInternal(string path, uint crc = 0, long offset = 0)
        {
            return ReadFromFileInternal(new AssetBundleLoadOptions(path, crc, offset));
        }

        public static AssetBundleLoadResult ReadFromFileInternal(AssetBundleLoadOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            var fullPath = Path.GetFullPath(options.Path);
            if (!File.Exists(fullPath)) throw new FileNotFoundException("AssetBundle file was not found.", fullPath);

            using (var crcStream = OpenOffsetStream(fullPath, options.Offset))
            {
                if (options.Crc != 0 && Crc32.Compute(crcStream) != options.Crc)
                {
                    throw new InvalidDataException("AssetBundle CRC does not match the expected value.");
                }
            }

            var bundleInfo = ReadBundleInfo(fullPath, options.Offset);
            var manager = new AssetsManager();
            using (var loadStream = OpenOffsetStream(fullPath, options.Offset))
            {
                var reader = new FileReader(fullPath, loadStream);
                manager.LoadPreparedFile(reader);
            }

            return BuildResult(fullPath, options, bundleInfo.Header, bundleInfo.Streams, manager);
        }

        private static Stream OpenOffsetStream(string fullPath, long offset)
        {
            var fileStream = File.Open(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return offset == 0 ? fileStream : new OffsetStream(fileStream, offset);
        }

        private static (BundleHeaderInfo Header, IReadOnlyList<BundleStreamInfo> Streams) ReadBundleInfo(string fullPath, long offset)
        {
            using var stream = OpenOffsetStream(fullPath, offset);
            using var reader = new FileReader(fullPath, stream);
            var bundleFile = new BundleFile(reader);
            var header = new BundleHeaderInfo
            {
                Signature = bundleFile.m_Header.signature,
                Version = bundleFile.m_Header.version,
                UnityVersion = bundleFile.m_Header.unityVersion,
                UnityRevision = bundleFile.m_Header.unityRevision,
                Size = bundleFile.m_Header.size,
                Flags = (uint)bundleFile.m_Header.flags
            };

            var streams = bundleFile.fileList.Select(file =>
            {
                var dummyPath = Path.Combine(Path.GetDirectoryName(fullPath), file.fileName);
                using var subReader = new FileReader(dummyPath, file.stream);
                return new BundleStreamInfo
                {
                    Path = file.path,
                    FileName = file.fileName,
                    Size = file.stream.Length,
                    FileType = subReader.FileType
                };
            }).ToArray();

            return (header, streams);
        }

        private static AssetBundleLoadResult BuildResult(string fullPath, AssetBundleLoadOptions options, BundleHeaderInfo header, IReadOnlyList<BundleStreamInfo> streams, AssetsManager manager)
        {
            var objects = manager.assetsFileList
                .SelectMany(file => file.Objects.Select(obj => new AssetObjectSummary
                {
                    SourceFile = file.fileName,
                    PathId = obj.m_PathID,
                    Type = obj.type,
                    Name = obj is NamedObject named ? named.m_Name : string.Empty,
                    ByteSize = obj.byteSize
                }))
                .ToArray();

            var containers = new List<AssetBundleContainerEntry>();
            foreach (var bundle in manager.assetsFileList.SelectMany(file => file.Objects).OfType<AssetBundle>())
            {
                foreach (var item in bundle.m_Container)
                {
                    var info = item.Value;
                    info.asset.TryGet(out Object target);
                    containers.Add(new AssetBundleContainerEntry
                    {
                        ContainerPath = item.Key,
                        PreloadIndex = info.preloadIndex,
                        PreloadSize = info.preloadSize,
                        TargetPathId = info.asset.m_PathID,
                        TargetName = target is NamedObject named ? named.m_Name : string.Empty,
                        TargetType = target?.type
                    });
                }
            }

            return new AssetBundleLoadResult
            {
                SourcePath = fullPath,
                Crc = options.Crc,
                Offset = options.Offset,
                Header = header,
                Streams = streams,
                SerializedFiles = manager.assetsFileList.Select(file => new SerializedFileInfo
                {
                    FileName = file.fileName,
                    UnityVersion = file.unityVersion,
                    ObjectCount = file.Objects.Count
                }).ToArray(),
                Objects = objects,
                Containers = containers
            };
        }
    }
}
```

- [ ] **Step 7：运行测试并提交**

运行：

```powershell
dotnet test AssetStudio.Tests/AssetStudio.Tests.csproj -f net6.0
git add AssetStudio/AssetBundleLoadOptions.cs AssetStudio/AssetBundleLoadResult.cs AssetStudio/AssetBundleInfoReader.cs AssetStudio/AssetsManager.cs AssetStudio.Tests/AssetBundleInfoReaderTests.cs
git commit -m "feat: add assetbundle loadfromfile reader"
```

期望：测试通过，生成主题为 `feat: add assetbundle loadfromfile reader` 的提交。

## Task 5：CLI 输出包内信息

**文件：**
- 新建 `AssetStudioBundleInfo/AssetStudioBundleInfo.csproj`
- 新建 `AssetStudioBundleInfo/Program.cs`
- 修改 `AssetStudio.sln`

- [ ] **Step 1：创建 CLI 项目**

运行：

```powershell
dotnet new console -n AssetStudioBundleInfo -f net6.0
dotnet add AssetStudioBundleInfo/AssetStudioBundleInfo.csproj reference AssetStudio/AssetStudio.csproj
dotnet sln AssetStudio.sln add AssetStudioBundleInfo/AssetStudioBundleInfo.csproj
```

期望：CLI 项目创建成功，并引用 `AssetStudio`。

- [ ] **Step 2：实现 Program.cs**

替换 `AssetStudioBundleInfo/Program.cs`：

```csharp
using System;
using System.Text.Json;
using AssetStudio;

if (args.Length == 0)
{
    Console.Error.WriteLine("Usage: AssetStudioBundleInfo <path> [--crc <uint>] [--offset <long>]");
    return 2;
}

var path = args[0];
uint crc = 0;
long offset = 0;

for (var i = 1; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--crc" when i + 1 < args.Length:
            crc = uint.Parse(args[++i]);
            break;
        case "--offset" when i + 1 < args.Length:
            offset = long.Parse(args[++i]);
            break;
        default:
            Console.Error.WriteLine("Unknown or incomplete argument: " + args[i]);
            return 2;
    }
}

var result = AssetBundleInfoReader.ReadFromFileInternal(path, crc, offset);
Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions
{
    WriteIndented = true
}));

return 0;
```

- [ ] **Step 3：运行样本**

运行：

```powershell
dotnet run --project AssetStudioBundleInfo/AssetStudioBundleInfo.csproj -- AssetBundle/ab_0_1860.ab --crc 0 --offset 0
```

期望：

```json
{
  "SourcePath": "D:\\Projects\\AssetStudio\\AssetBundle\\ab_0_1860.ab",
  "Crc": 0,
  "Offset": 0,
  "Header": {
    "Signature": "UnityFS",
    "Version": 6
  }
}
```

真实输出还会包含 `Streams`、`SerializedFiles`、`Objects`、`Containers`。

- [ ] **Step 4：提交 CLI**

运行：

```powershell
git add AssetStudioBundleInfo/AssetStudioBundleInfo.csproj AssetStudioBundleInfo/Program.cs AssetStudio.sln
git commit -m "feat: add assetbundle info cli"
```

期望：生成主题为 `feat: add assetbundle info cli` 的提交。

## Task 6：样本验证与最终检查

**文件：**
- 修改 `AssetStudio.Tests/AssetBundleInfoReaderTests.cs`

- [ ] **Step 1：加入本地样本验证测试**

追加测试：

```csharp
        [Fact]
        public void ReadsLocalAb01860SampleWhenPresent()
        {
            var samplePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "AssetBundle", "ab_0_1860.ab"));
            if (!File.Exists(samplePath))
            {
                return;
            }

            var result = AssetBundleInfoReader.ReadFromFileInternal(samplePath, 0, 0);

            Assert.Equal("UnityFS", result.Header.Signature);
            Assert.Equal(6u, result.Header.Version);
            Assert.NotEmpty(result.Streams);
            Assert.NotEmpty(result.SerializedFiles);
            Assert.NotEmpty(result.Objects);
        }
```

- [ ] **Step 2：跑完整测试**

运行：

```powershell
dotnet test AssetStudio.Tests/AssetStudio.Tests.csproj -f net6.0
```

期望：全部测试通过。

- [ ] **Step 3：生成本地 JSON 结果**

运行：

```powershell
New-Item -ItemType Directory -Force -Path .codex-output
dotnet run --project AssetStudioBundleInfo/AssetStudioBundleInfo.csproj -- AssetBundle/ab_0_1860.ab --crc 0 --offset 0 > .codex-output/ab_0_1860.info.json
```

期望：命令退出码为 0，`.codex-output/ab_0_1860.info.json` 中 `Header.Signature` 为 `UnityFS`。

- [ ] **Step 4：构建核心库和 CLI**

运行：

```powershell
dotnet build AssetStudio/AssetStudio.csproj -f net6.0
dotnet build AssetStudioBundleInfo/AssetStudioBundleInfo.csproj -f net6.0
```

期望：两个 build 都成功。

- [ ] **Step 5：提交样本验证测试**

运行：

```powershell
git add AssetStudio.Tests/AssetBundleInfoReaderTests.cs
git commit -m "test: validate assetbundle sample reader"
```

期望：生成主题为 `test: validate assetbundle sample reader` 的提交。

- [ ] **Step 6：最终 git 状态检查**

运行：

```powershell
git status --short
```

期望只剩本地样本和本地输出未跟踪：

```text
?? AssetBundle/
?? .codex-output/
```

- [ ] **Step 7：汇总 `ab_0_1860.ab` 包内信息**

从 `.codex-output/ab_0_1860.info.json` 汇报：

```text
Header signature:
Header version:
Unity version:
Unity revision:
Stream count:
Serialized file count:
Object count:
Container count:
First 10 container entries:
```

每个值都必须来自 CLI 生成的 JSON，不要猜。

## 自检

- 已覆盖用户要求：
  - 开始前检查 IDA MCP：Task 2 Step 1。
  - 新分支：Task 1 Step 2。
  - 与 `libunity.so` 的 LoadFromFile_Internal 对齐：证据写入 Task 2，实现落在 Task 4。
  - 使用 `AssetBundle/ab_0_1860.ab`，`crc = 0`，`offset = 0`：Task 5 和 Task 6。
  - 获取包内信息：`AssetBundleLoadResult` 和 CLI JSON。
- 无占位实现：
  - 每个新增源文件都有明确职责。
  - 每个代码步骤提供了可执行代码。
  - 样本输出值要求从实际 JSON 读取。
- 类型一致：
  - API 为 `AssetBundleInfoReader.ReadFromFileInternal(...)`。
  - 返回 `AssetBundleLoadResult`。
  - CLI、测试和核心库使用同一套 public API。
