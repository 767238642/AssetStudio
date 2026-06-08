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
