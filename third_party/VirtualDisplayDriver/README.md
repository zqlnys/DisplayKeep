# Virtual Display Driver 26.12.3

这个目录包含上游发布的 x64 驱动文件和 [MIT 许可证](LICENSE.txt)。DisplayKeep 在构建时将这些文件原样嵌入程序，安装前由 [Monitor.cs](../../src/Monitor.cs) 校验文件内容。配置中的分辨率和刷新率在安装时生成。

- [上游源代码](https://github.com/VirtualDrivers/Virtual-Display-Driver/tree/26.12.3)
- [上游发布页](https://github.com/VirtualDrivers/Virtual-Display-Driver/releases/tag/26.12.3)
- [原始压缩包 VirtualDisplayDriver-x64.Driver.Only.zip](https://github.com/VirtualDrivers/Virtual-Display-Driver/releases/download/26.12.3/VirtualDisplayDriver-x64.Driver.Only.zip)

原始压缩包的 SHA-256 为 `9238068c6288e05445381e7bfb111d71e1a554d44f5f9293d5156d181c83c066`。

| 原始文件 | SHA-256 |
| --- | --- |
| MttVDD.cat | `EE3501E3120210E16CF198B57CAC55B23F4AD41A58F597199D99C47D6A5F5AC8` |
| MttVDD.dll | `B0E39E6EA01171F1DCA7B047D09100400F40883CE6A4FE1B37EB80AC095D7828` |
| MttVDD.inf | `2CB2BBF71A3174BC37E5E12BE245EB8B767B6B3AAC0AB2B36DA55CCC61F943B9` |
| vdd_settings.xml | `F2D9D56CB62AB7F406B47B0C351AEBE8B22486E7567953D591F69D439E03A535` |

请保留文件的原始字节。更换驱动版本时，一并核实发布来源、签名和许可证，更新应用内的校验值，再运行 `.\build.cmd test`。
