# I18n Overrider 实现说明

> 本文档是 I18n Overrider 的唯一实现参考。任何实现调整（新增/删除文件、改变补丁目标、改变覆盖优先级、改变异常处理策略等）都必须同步修改本文档。

## 1. 目标

I18n Overrider 由两部分组成：

- **加载器模组**：`I18nOverrider`。
- **翻译内容包**：通过 `ContentPackFor` 指向加载器，并在 `manifest.json` 的 `Custom.I18nOverrider.TargetModID` 中声明目标模组。

加载器在运行期拦截目标模组的 `helper.Translation.Get(...)`，把翻译包中对应语言的文本作为覆盖结果返回。未命中覆盖时，必须原样保留目标模组/SMAPI 的原始结果。

### 非目标

首版明确不覆盖以下 API：

- `ITranslationHelper.ContainsKey`
- `ITranslationHelper.GetKeys`
- `ITranslationHelper.GetTranslations`
- `ITranslationHelper.GetInAllLocales`

因此：

- 目标模组如果先调用 `ContainsKey` 再决定是否 `Get`，而某个键只存在于翻译包、不存在于目标模组，则可能不会触发覆盖。
- 目标模组如果直接展示 `GetKeys()`/`GetTranslations()` 的结果，这些列表仍是原值。

首版也不改变目标模组的 `Translation` 内部状态，只替换 `Get` 的返回值。

## 2. 最终采用的架构

### 2.1 总流程

1. 加载器在 `Entry` 中调用 `helper.ContentPacks.GetOwned()`，取得所有 `ContentPackFor` 指向自己的内容包。
2. 对每个内容包读取 `manifest.json` 的 `Custom.I18nOverrider.TargetModID`。
3. 建立 `目标模组 ID -> 翻译包列表` 的映射。
4. 用 Harmony 给 SMAPI 的 `TranslationHelper` 的两个 `Get` 重载安装 Postfix。
5. Postfix 通过 `__instance` 的公共 `ITranslationHelper.ModID` 判断当前翻译 helper 属于哪个模组。
6. 命中目标映射后，直接使用该翻译包自己的 `IContentPack.Translation.Get(...)` 解析覆盖文本。
7. 只有解析出非空 `Translation` 时才替换 `__result`；否则保留原值。
8. 整个 Postfix 用 try-catch 包裹，异常只记录到加载器日志，不向目标模组抛出。

### 2.2 为什么直接替换 `__result` 不能按“字符串”做

- `TranslationHelper.Get` 返回类型是 `Translation`，不是 `string`。
- `Translation` 的构造函数是 `internal`，加载器无法 `new Translation(locale, key, text)`。
- 所以不能从覆盖文本直接构造一个 `Translation`。

本实现的做法是：**返回翻译包自己的 `Translation` 对象**。它由 SMAPI 的内容包翻译 helper 生成，公开行为与目标模组的 `Translation` 一致，并且天然支持后续的 `.Tokens(...)`、`.Default(...)`、`.ToString()` 等链式调用。

### 2.3 为什么不再手动解析 `i18n/*.json`

SMAPI 已经为每个内容包加载了翻译：

- 内容包加载时创建 `TranslationHelper` 并交给 `SetMod`。
- `ReloadTranslations` 会遍历所有模组（包括内容包）并调用 `SetTranslations`。
- 语言切换时会遍历所有模组并调用 `SetLocale`。
- SMAPI 已处理：
  - `i18n/<locale>.json` 和 `i18n/<locale>/*.json`；
  - locale 文件名小写化/Trim；
  - `default` 作为所有语言最后 fallback；
  - 空 locale 视为 `en`；
  - JSON 注释；
  - 缺失文件；
  - JSON 解析失败；
  - 重复键（大小写不敏感）。

因此加载器不构建 `(TargetModID, Locale, Key) -> Text` 的文本映射，只构建 `TargetModID -> IContentPack[]`。真正的 locale/fallback 解析交给翻译包自己的 `Translation`。

### 2.4 关于 `default.json` 和 fallback

- `default.json` 不是某个具体 locale，而是所有 locale 的最后 fallback。
- 如果手动建文本映射并且只查当前 locale，`default.json` 永远不会命中；要实现它就必须自己复制 `zh-CN -> zh -> default` 的 fallback，这会与 SMAPI 内置行为重复并产生偏差。
- 使用 `pack.Translation.Get(key)` 时，SMAPI 已经为这个包执行 fallback，加载器不需要、也不应该再实现一套。

### 2.5 多个翻译包指向同一目标

- 一个目标模组可以对应多个翻译包（例如中文包、日文包）。
- 列表按 `Manifest.UniqueID` 的 `OrdinalIgnoreCase` 升序排序。
- Postfix 按该顺序遍历，取**第一个** `HasValue()` 为 true 的翻译包。
- 启动时对“多个包指向同一目标”记录 Info 日志，列出顺序。
- 如果多个包都能为同一 locale 提供同一个键，则第一个包胜出；这是明确且可解释的优先级，不保证符合所有包作者的预期，文档中必须保留此说明。

### 2.6 防递归

- 加载器维护自己拥有的翻译包 ID 集合。
- 如果 `__instance.ModID` 属于翻译包自身，Postfix 直接返回原值。
- 再加一个线程静态的“正在解析”标志，包住对 `pack.Translation.Get` 的调用；即使未来出现自引用/互相引用，也不会无限递归。

## 3. 文件结构

```text
I18nOverrider/
├─ IMPLEMENTATION.md              // 本文档
├─ I18nOverrider.sln
├─ I18nOverrider/
│  ├─ I18nOverrider.csproj        // net6.0 + EnableHarmony
│  ├─ manifest.json               // 加载器清单，UniqueID 必须与翻译包一致
│  ├─ ModEntry.cs                 // 发现翻译包、构建映射、安装/卸载补丁
│  └─ TranslationPatch.cs         // Harmony Postfix 与覆盖解析
└─ Sample/                        // 示例翻译包，仅作结构参考，不参与构建
```

## 4. 清单格式

加载器 `manifest.json`：

- `UniqueID` 必须为 `CuteCat233.I18nOverrider`，与 Sample 的 `ContentPackFor.UniqueID` 一致。
- `EntryDll` 为 `I18nOverrider.dll`。
- 使用 `MinimumApiVersion` 标明最低 SMAPI 版本。

翻译包 `manifest.json`：

```json
{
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

注意：

- `IManifest` 没有 `Custom` 属性；`Custom` 会进入 `ExtraFields`。
- 本实现**重新读取** `manifest.json` 成强类型模型，而不是通过 `manifest.Custom` 访问。
- `TargetModID` 必须是单个字符串；带 `,`/`;` 的值会被视为不支持并跳过。
- `TargetModID` 为空、类型错误、目标模组未加载、目标等于加载器自身、目标是内容包，都会被跳过并记录日志。

## 5. Harmony 补丁

### 5.1 补丁目标

- 程序集：`StardewModdingAPI`
- 类型：`StardewModdingAPI.Framework.ModHelpers.TranslationHelper`（internal）
- 方法：
  - `public Translation Get(string key)`
  - `public Translation Get(string key, object? tokens)`

两个重载都必须补：

- 只补 `Get(string)` 会漏掉直接调用 `Get(key, tokens)` 的模组。
- 只补 `Get(string, object?)` 会漏掉普通 `Get(key)` 调用。
- token 重载必须用 `pack.Translation.Get(key, tokens)`，否则覆盖文本中的 `{{token}}` 不会被替换。

### 5.2 目标定位

- 通过 `typeof(Mod).Assembly.GetType("StardewModdingAPI.Framework.ModHelpers.TranslationHelper")` 定位，避免写死程序集名。
- 用精确参数类型 `GetMethod` 定位两个重载。
- 任一步失败：记录 Error，禁用覆盖，不抛异常。
- 只有至少一个可用翻译包时才安装补丁。

### 5.3 Postfix 行为

无 token 重载：

- 判 `__result` 非空；
- 判 `__instance` 可转为 `ITranslationHelper`；
- 判 `key` 非空；
- 判当前线程是否正在解析（防递归）；
- 通过 `ModID` 查目标包列表；
- 按顺序取第一个 `HasValue()` 的 `Translation`；
- 命中才赋 `__result`；
- 整个方法体 try-catch。

带 token 重载：

- 与上面相同，但解析时使用 `pack.Translation.Get(key, tokens)`。

### 5.4 禁止事项

- 不反射 `TranslationHelper.Mod`、`TranslationHelper.Translator` 等私有字段。
- 不使用 `new Translation(...)`。
- 不使用 `__result.ToString()` 判断有没有翻译；缺失时会得到 `(no translation:key)`。必须用 `HasValue()`。
- 不在 Postfix 中调用 `__instance.Get(...)`。
- 不把异常 rethrow 给目标模组。

## 6. 异常与日志

### 6.1 日志归属

SMAPI 的事件系统会按“事件处理器所属模组”归因异常：

- 事件回调异常会记录为 `This mod failed in the ... event`，归到目标模组；
- `Entry` 异常会归到对应模组的 `Entry`。

Harmony 本身不会把补丁异常自动归到加载器。因此 Postfix 必须捕获全部异常，并通过加载器自己的 `Monitor` 记录。

### 6.2 处理策略

- Postfix 内捕获所有 `Exception`。
- 异常时不修改 `__result`，让它保持原值。
- 最多记录 3 条错误，避免 `Get` 高频调用时刷屏。
- 启动期的补丁安装失败、翻译包读取失败等，逐项记录，不影响加载器继续运行。
- 翻译包的 i18n 解析错误由 SMAPI 自己记录到翻译包名下；加载器不重复解析 i18n。

## 7. 构建和打包

- 项目目标框架：`net6.0`。
- 必须设置 `<EnableHarmony>true</EnableHarmony>`，否则 ModBuildConfig 不会引用 `0Harmony.dll`。
- 不手动打包 `0Harmony.dll`，由 SMAPI 提供。
- 构建命令（本地验证）：

```powershell
dotnet build .\I18nOverrider.sln -warnaserror -p:EnableModDeploy=false -p:EnableModZip=false
```

- 实际发布构建可使用 ModBuildConfig 默认的部署/压缩行为。

## 8. 已知限制

1. 只覆盖 `Get`；`ContainsKey`/`GetKeys`/`GetTranslations`/`GetInAllLocales` 不覆盖。
2. 目标模组如果在加载器安装补丁之前的 `Entry` 中调用 `Get` 并缓存字符串，这些早期结果不会被覆盖。
3. `TranslationHelper` 是 SMAPI 内部类型，未来 SMAPI 版本可能移动/重命名/改签名；本实现会检测失败并禁用覆盖，但无法保证跨版本始终可用。
4. 多个翻译包指向同一目标时的“第一个有值者胜”是本加载器定义的优先级，不是 SMAPI 契约。
5. 翻译包列表在游戏启动时固定；新增/删除翻译包需要重启游戏。`reload_i18n` 只刷新翻译文本，不刷新内容包列表。
6. 不缓存 `Translation` 文本，避免 locale 切换或 `reload_i18n` 后使用过期文本。

## 9. 验收用例

- `zh` 环境：GMCM 菜单显示 Sample 的 `"config.buttons.save-and-close": "此为测试项"`。
- `zh` 环境：`config.rebind-key.title` 的 `{{optionName}}` 被替换为实际参数，而不是原样显示。
- `en` 环境：Sample 只有 `zh.json`，目标模组原文不变。
- 其他模组的翻译不受影响。
- 删除/改错 `TargetModID`：加载器记录跳过，不崩溃。
- 人为制造坏 JSON：SMAPI 在翻译包名下记录解析错误，加载器仍正常，目标原文不变。
- `reload_i18n` 后修改 Sample 文本：新文本生效。
- `harmony_summary` 能看到加载器安装的补丁。
- 多个包指向同一目标：按 `UniqueID` 升序稳定选择，日志可解释。

## 10. 验证记录

已完成：

- `dotnet build .\I18nOverrider.sln -warnaserror -p:EnableModDeploy=false -p:EnableModZip=false`：0 警告、0 错误。
- `dotnet build .\I18nOverrider.sln -c Release -warnaserror -p:EnableModDeploy=false -p:EnableModZip=true`：0 警告、0 错误，生成 `I18nOverrider 1.0.0.zip`，其中包含 `manifest.json` 和 `I18nOverrider.dll`。
- 使用 SMAPI 4.5.2 的 Json.NET 设置反序列化 Sample `manifest.json`，`Custom.I18nOverrider.TargetModID` 能正确读出 `spacechase0.GenericModConfigMenu`。
- 使用一个临时逻辑验证程序（不进入本仓库）直接调用 `TranslationPatch`，通过 7 项检查：
  - 正常覆盖；
  - 非目标模组不受影响；
  - 缺失键保留原文；
  - locale 不一致保留原文；
  - 翻译包自身 helper 不被覆盖；
  - token 重载能替换 `{{name}}`；
  - 解析异常被吞掉且保留原文。

未完成/未确认：

- 未在真实游戏内启动 SMAPI 验证 Harmony 注入。当前环境用 .NET 10/PowerShell 调用 Harmony 会触发 CLR 崩溃，不能作为有效验证；游戏运行在 .NET 6，风险需在游戏内确认。
- 未实际调用 `TranslationHelper.Get` 做端到端测试；上述逻辑验证使用真实的 `Translation` 类型和 fake helper/pack。
- 未验证 GMCM 的完整 UI 行为，只验证了覆盖和 token 的代码路径。

## 11. 变更记录

| 日期 | 变更 |
|---|---|
| 2026-12-04 | 初版：确定使用 `GetOwned` + 内容包 `Translation` + 双 `Get` 重载 Postfix + 完整异常保护。 |
| 2026-12-04 | 落地实现：新增 `TranslationPatch.cs`、`manifest.json`；构建与逻辑验证记录见第 10 节。 |
