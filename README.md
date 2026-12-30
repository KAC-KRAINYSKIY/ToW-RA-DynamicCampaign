# ToW-RA-DynamicCampaign

> **Disclaimer / 版权声明**  
> This is an unofficial fan-made project and is not affiliated with or endorsed by the developers or publishers of *Theatre of War: Rearmed* or *Call to Arms - Gates of Hell*. **All original game assets, binaries, models, textures, and missions remain the property of their respective copyright holders.** The MIT License applies only to the original source code and configuration files in this repository. A small number of unmodified reference/configuration files are included solely for compatibility fixes; heavy 3D model and texture packs are not stored in this Git repository and are distributed separately inside Release packages. A copy of *Theatre of War: Rearmed* is required.
>
> 本项目为非官方爱好者自制项目，与《Theatre of War: Rearmed》及《Call to Arms - Gates of Hell》的开发商或发行商无任何关联，亦未获得其认可或背书。**所有原版及第三方游戏资产、二进制文件、模型、贴图与任务文件的版权均归原权利人所有。** 本仓库的 MIT 协议仅适用于项目原创代码与配置文件；仓库仅因兼容性修复目的包含极少量未经修改的引用/配置文件，不托管重型 3D 模型与贴图文件（仅随 Release 压缩包附带分发），不分发任何游戏本体文件。使用本项目需拥有《Theatre of War: Rearmed》。

---

## 使用说明（中文）

### 1. 环境要求
- Windows 10 / 11（64 位，系统自带 .NET Framework 4.x）
- **《Theatre of War: Rearmed》**

### 2. 下载与安装
1. 前往本仓库右侧 **Releases** 页面下载最新版压缩包。
2. 将压缩包**完整解压**到任意可写目录（例如 `D:\Games\ToW_DynamicCampaign\`），解压后包含两个文件夹：
   - `ToW_DynamicCampaign/`：主程序与战役配置主体
   - `ModelAssets/`：附加模型与贴图资源（将此文件夹内的 `3dobj` 复制到 `ToW_DynamicCampaign\Data\ModAssets\` 即可启用）
3. 双击运行 `ToW_DynamicCampaign\ToW_DynamicCampaign.exe`。
   - 首次启动会自动探测系统语言（简体中文 / English）与游戏目录；如未自动找到，按弹窗提示手动选择游戏根目录即可。
   - 若放置在只读目录（如 `Program Files`），存档与配置会自动回退保存到 `%LocalAppData%\ToW_DynamicCampaign`。

### 3. 基本玩法流程
1. **新建战役**：点击顶部「新建战役」，选择阵营（苏军 / 德军）、战区与难度。
2. **科技树与部队整备**：在「科技树研发」解锁单位与支援，在「核心部队与战外支援整备」征召单位、调整编制、补员、维修或进行班组成员调拨。
3. **生成并开战**：在「当日战场与出击」点击「生成并启动游戏」，程序会自动生成 `mods\ToW_DynamicConquest` 并拉起游戏进入对应动态任务。
4. **战后结算**：战斗结束并完成游戏内结算后退出，指挥端会自动同步击杀、伤亡、勋章、经验、受损部件与缴获装备，进入下一天。

### 4. 其他功能
- **兼容其他 Mod**：在顶部「模组管理」中可管理本地与 Steam 创意工坊 Mod 的叠加与优先级。
- **科技树编辑器**：运行 `Launch_TechTree_Editor.bat` 可可视化编辑阵营科技树。

### 5. 从源码编译（开发者）
无需安装 Visual Studio 或外部 NuGet 依赖，在仓库根目录直接运行：
```bat
build.bat
```

---

## Usage Guide (English)

### 1. Requirements
- Windows 10 / 11 (64-bit, built-in .NET Framework 4.x)
- ***Theatre of War: Rearmed***

### 2. Download & Installation
1. Download the latest release archive from the **Releases** page.
2. **Extract the entire archive** to any writable directory (e.g. `D:\Games\ToW_DynamicCampaign\`). It contains two folders:
   - `ToW_DynamicCampaign/`: Main application and campaign data/configs
   - `ModelAssets/`: Additional 3D models & textures (copy the `3dobj` folder inside into `ToW_DynamicCampaign\Data\ModAssets\` to enable)
3. Run `ToW_DynamicCampaign\ToW_DynamicCampaign.exe`.
   - Automatically detects OS language (English / Simplified Chinese) and your *Theatre of War: Rearmed* folder (or prompts you to locate it).
   - If extracted to a read-only folder (e.g. `Program Files`), saves and config automatically fall back to `%LocalAppData%\ToW_DynamicCampaign`.

### 3. Basic Workflow
1. **New Campaign**: Click **New** in the top bar and choose your faction (USSR / Germany), theater, and difficulty.
2. **Tech Tree & Core Force**: Research units/supports in **Tech Tree**, and recruit, deploy, repair, reinforce, or transfer crew in **Core Force & Support**.
3. **Launch Battle**: Click **Generate & Launch Game** in **Daily Battle** to generate `mods\ToW_DynamicConquest` and launch directly into the mission.
4. **After-Action Sync**: After completing the mission and post-battle screen, exit the game; kills, casualties, medals, XP, part damage, and captured equipment sync automatically for the next day.

### 4. Additional Features
- **Mod Compatibility**: Use **Mod Manager** to manage local and Steam Workshop mod overlays and load order.
- **Tech Tree Editor**: Run `Launch_TechTree_Editor.bat` to edit faction tech trees visually.

### 5. Build from Source (Developers)
No Visual Studio or external NuGet packages required. Run in the repository root:
```bat
build.bat
```
