# I18n Overrider

I18n Overrider 是一个 SMAPI 加载器模组，让翻译内容包可以覆盖其他模组的翻译文本，而不需要修改目标模组。

## 功能

- 翻译包声明目标模组后，只覆盖该模组的文本，其他模组不受影响。
- 按游戏当前语言读取翻译文本；没有可用文本时，保持目标模组原文。
- 支持 `{{token}}` 占位符，例如 `{{optionName}}`。
- 兼容目标模组先用 `ContainsKey` 判断翻译是否存在、再调用 `Get` 的写法。
- 同一个目标模组可以安装多个翻译包。
- 翻译包与加载器分离，新增语言不需要更新目标模组。

## 安装

1. 安装 SMAPI 4.x。
2. 下载并解压 I18n Overrider 到游戏的 `Mods/I18nOverrider` 文件夹。
3. 将翻译包解压到 `Mods` 下的任意位置。
4. 启动游戏。

## 翻译包格式

翻译包的 `manifest.json` 需要通过 `ContentPackFor` 指向加载器，并在 `Custom.I18nOverrider.TargetModID` 中声明目标模组：

```json
{
  "Name": "示例翻译",
  "Author": "YourName",
  "Version": "1.0.0",
  "Description": "目标模组的示例翻译。",
  "UniqueID": "YourName.ExampleTranslation",
  "ContentPackFor": {
    "UniqueID": "CuteCat233.I18nOverrider"
  },
  "Custom": {
    "I18nOverrider": {
      "TargetModID": "spacechase0.GenericModConfigMenu"
    }
  }
}
```

翻译文本放在翻译包自己的 `i18n` 文件夹中，例如 `i18n/zh.json`：

```json
{
  "some.key": "翻译文本",
  "some.token.key": "你好，{{name}}"
}
```

`TargetModID` 必须与目标模组 `manifest.json` 中的 `UniqueID` 一致。可以使用 `default.json` 提供回退文本。

## 注意事项

- 目标模组必须已安装；目标未安装时，对应翻译包会被忽略。
- 会改变按翻译键获取到的文本以及 `ContainsKey` 的结果；不会改变 `GetKeys`、`GetTranslations` 等翻译列表查询结果。
- 只处理使用 SMAPI 翻译接口的文本；游戏本体文本或未使用该接口的文本不会被覆盖。
- 目标模组如果在启动时缓存了文本，覆盖可能不会生效。
- 新增或删除翻译包后需要重启游戏。
- 多个翻译包指向同一目标时，会按翻译包 `UniqueID` 排序，使用第一个有可用文本的包。

## 从源码构建

需要 .NET 6 SDK、已安装 SMAPI 的游戏环境，以及 ModBuildConfig 能定位到的游戏目录。

```powershell
dotnet build I18nOverrider.sln
```

## 许可证

本项目使用 [MIT License](LICENSE)。
