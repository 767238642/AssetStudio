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

## ab_0_1860.ab 变体证据

- 样本是 `UnityFS` version 6，但普通 UnityFS header 读取会把 `compressedBlocksInfoSize` 读成 2，无法得到真实 blocks directory。
- 样本内存在多个 Zstd frame，frame descriptor 带 dictionary id `0x67D68118`。
- `libunity.so` 中 `sub_870760` 使用 `unk_1128778` 初始化 Zstd 字典，长度为 `112640` 字节；字典头为 `37 A4 30 EC 18 81 D6 67`，与样本 frame 的 dictionary id 匹配。
- `sub_87088C` 调用 Zstd 解压路径，错误字符串为 `Zstd decompress Error: %s`。
- 对齐实现将该字典作为 AssetStudio 嵌入资源，并在 `BundleFile` 中识别带该 dictionary id 的 Zstd frame，解压后再交给现有 `FileReader -> SerializedFile -> AssetBundle` 流程。

## AssetStudio 对齐决策

- `path` 必须存在。
- `offset` 是 AssetBundle 数据起始字节偏移。
- `crc = 0` 跳过 CRC 校验。
- `crc != 0` 时，对 offset 之后到 EOF 的数据计算 CRC32；不匹配则不加载。
- 对 `ab_0_1860.ab` 这种受 Zstd 字典保护的 UnityFS 变体，AssetStudio 只复用 libunity 中已确认的 dictionary id `0x67D68118` 分支，不改变普通 UnityFS/LZMA/LZ4 解析逻辑。
- 不模拟 Unity 的缓存、异步请求和生命周期，只对齐文件读取与解析输入语义。

## 地址更新

- 旧地址 `0xD227A0` 已被用户更新为 `sub_1AC344`。
