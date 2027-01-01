# IndustrialDataGridView

`IndustrialDataGridView<T>` 同时提供 **.NET Framework 4.8** 和 **.NET 10** 两个版本，包含：

- **IndustrialDataGridView**：类库，生成 `IndustrialDataGridView.dll`；
- **IndustrialDataGridView.Tests**：MSTest 测试（88 个用例，覆盖控件行为与回归）；
- **IndustrialDataGridView.Demo**：Windows 窗体演示程序。

**主分支同时包含两个版本。**

当前版本：**v1.0.1**（2027-01-01，对应 Git tag `v1.0.1`，两个框架的程序集版本均为 1.0.1.0）。变更见 [v1.0.1 变更](#v101-变更)。

## 版本选择

| 版本 | 目标框架 | 解决方案 | 说明 |
|---|---|---|---|
| .NET Framework 4.8 | `v4.8` | `IndustrialDataGridView.sln` | 根目录版本，面向现有 .NET Framework 调用方 |
| .NET 10 | `net10.0-windows` | [`net10/IndustrialDataGridView.NET10.sln`](net10/IndustrialDataGridView.NET10.sln) | 独立移植工程，见 [`net10/README.md`](net10/README.md) |

两个版本当前各有 **88 项测试**，并且**共用同一份源码**（`net10/` 的三个工程通过链接文件编译根目录 `src/` 下的源文件，不再保留副本）。.NET 10 版本与 .NET Framework 版本的刷新速度、处理器和内存占用对比见 [net10/PERFORMANCE.md](net10/PERFORMANCE.md)。

## 冻结与维护策略

本项目自 **v1.0.0**（2026-12-10）起进入**功能冻结**，对应 Git tag `v1.0.0`：

- **不再新增功能、不重构、不扩大支持范围**；
- 保留三类维护：依赖与安全更新（如 `Newtonsoft.Json` 安全通告）、新 .NET 目标框架适配、现场缺陷修复；
- 任何维护都必须在 .NET Framework 4.8 与 .NET 10 两套测试上重新验证（当前各 88 项），并按语义递增版本号（修复递增补丁号，兼容性变化递增次版本号）；
- 冻结时仍接受、但不再修改的残留风险见[已接受的残留风险](#已接受的残留风险冻结基线)。

**v1.0.1 例外**：v1.0.1（2027-01-01，对应 Git tag `v1.0.1`）是冻结后的一次功能变更——控件改为单模式（固定虚拟模式），含不兼容变化，按补丁号发布；内容与升级注意事项见 [v1.0.1 变更](#v101-变更)。除这次例外，上述策略继续适用。

## v1.0.1 变更

v1.0.1（2027-01-01，对应 Git tag `v1.0.1`）把控件改为**单模式**：固定使用 `DataGridView` 虚拟模式，不再绑定 `DataSource`，让同一个控件同时覆盖大数据量显示和高速列刷新两种场景。

### 特性

- **固定虚拟模式**：单元格的值在绘制时由 `CellValueNeeded` 按显示索引从 `Table.DefaultView` 读取，不驻留在网格中；行数只与 `RowCount` 同步。
- **行上限提高并可按实例调整**：默认行上限由 1000 提到 100000（`MaxRowCount` 常量），新增实例属性 `RowLimit`。
- **写入后按单元格精确重绘**：控件自己的写入（`SetCell` / `ApplyUpdates` / `PostUpdates`）只失效发生变化的单元格，批处理结束时统一刷新；`SetRow` 仍按整行重绘。
- **行高统一**：所有行使用 `RowTemplate.Height`。行高变化（字号、DPI、样式）时控件重建行集合，并恢复滚动位置与选中内容。
- **选中内容跟随原数据行**：增删行和行高重建后，选中内容仍对应原来的行。
- **行数自动同步**：监听 `Table.DefaultView.ListChanged`，宿主在 UI 线程改 `Table.DefaultView.Sort` / `RowFilter` 或直接增删 `Table.Rows` 时，控件同步 `RowCount` 并重绘。
- **排序**：排序表达式写入 `Table.DefaultView.Sort`，列头箭头由控件设置；列头单击、Shift+单击多列排序和 `SortBy` 的用法不变。
- **测试与演示**：测试由 86 项增加到 88 项，新增“增删行与行高变化时选中内容跟随原对象”和“宿主直接改视图过滤时行数与取值跟随”；Demo 初始数据由 500 行改为 8000 行。

性能方面，原型阶段在同一台机器、相同数据量下与绑定模式对比，虚拟模式的全量刷新和可见刷新整体不慢于绑定模式，256 列时内存占用更低；单模式改造完成后没有重新测量。

### 不兼容变化（升级须知）

- 框架的 `DataGridView.Sort(...)` 在虚拟模式下不可用（抛 `InvalidOperationException`），改用 `SortBy` 或列头点击。
- `SortedColumn` 恒为 `null`，`DataBoundItem` 恒为 `null`；需要显示行到数据行的映射时用 `GetVisibleDataRowIndexes()`。
- 所有行等高；行高变化会重建行集合，宿主直接设置的单行/单元格样式会丢失。
- 行上限默认 100000；需要保持 1000 行上限的宿主请设置 `RowLimit = 1000`。
- 宿主直接写 `Table` 的单元格值不会触发重绘，请通过控件的写入接口更新。
- 不要给控件绑定 `DataSource` 或关闭 `VirtualMode`；控件检测到后会明确报错。

## 数据源约束

控件的 `Table` 必须是**独立单表**：

- 不能加入 `DataSet`（`Table.DataSet` 必须为 `null`）；
- 不能带外键（父表）或 `DataRelation`；
- 控件不做跨表校验，也不复制关联表数据；主从数据的校验与维护由宿主负责。

不符合时，`ShowRows` / `ClearRows` / `SetCell` / `ApplyUpdates` 等行列操作抛 `InvalidOperationException`，后台消费按失败计数（`FailedCellUpdateCount`），不会写入任何单元格。单表内的表达式列（`DataColumn.Expression`）、唯一约束和 `ReadOnly` 列仍然支持。

## 环境

- Windows
- .NET Framework 4.8 Targeting Pack
- Visual Studio / Build Tools，包含 .NET Framework 4.8 开发工具和 C# 7.3 或更新编译器
- NuGet 包：Newtonsoft.Json 13.0.4、MSTest 3.11.1（首次还原需要网络或本机 NuGet 缓存）

## 目录

```
IndustrialDataGridView.sln
src/
  IndustrialDataGridView/
    IndustrialDataGridView.cs
    ColumnStruct.cs
    InternalLog.cs
    IndustrialDataGridView.csproj
  IndustrialDataGridView.Tests/
    Tests/IndustrialDataGridViewTests.cs
    Tests/TestHelpers.cs
    IndustrialDataGridView.Tests.csproj
  IndustrialDataGridView.Demo/
    DemoGrid.cs
    MainForm.cs
    Program.cs
    IndustrialDataGridView.Demo.csproj
packages/            # NuGet 还原目录，不提交
net10/
  IndustrialDataGridView.NET10.sln
  src/
  README.md
  PERFORMANCE.md
run-tests.ps1
```

## VS WinForms 设计器

`IndustrialDataGridView<T>` 是**泛型抽象基类**，WinForms 设计器不能直接实例化泛型/抽象控件，所以不能直接从工具箱拖它。正确做法是增加一个具体、非泛型子类：

```csharp
public sealed class ChannelGrid : IndustrialDataGridView<Channel>
{
    // 设计器需要公开无参构造
    public ChannelGrid()
        : base(CreateDefaultColumns(), Color.Black, Color.DarkBlue)
    {
    }

    private static IReadOnlyList<ColumnStruct> CreateDefaultColumns()
    {
        return new[]
        {
            new ColumnStruct { columnName = "Name", columnType = typeof(string), headerText = "通道", width = 120 },
            new ColumnStruct { columnName = "Value", columnType = typeof(double), headerText = "值", width = 100, format = "F3" }
        };
    }

    protected override object[] GetRowValues(Channel c)
    {
        return new object[] { c.Name, c.Value };
    }
}
```

步骤：

1. 把上述具体类放在窗体所在项目（或窗体引用的类库）中；
2. 确保类是 `public`、**有公开无参构造函数**，且构造函数里不要访问数据库/设备；
3. 重新生成项目；
4. 在工具箱中“选择项”加入该具体类，或直接把它拖到窗体上。

Demo 中的 `DemoGrid` 已改成 `public` 并提供无参构造，可作为模板。注意：设计器创建的是无参构造中的默认列；如果不同窗体需要不同列，建议在代码中创建控件，或为该场景再做一个具体适配类。

## 编译

用 Visual Studio 打开 `IndustrialDataGridView.sln`，或：

```powershell
msbuild IndustrialDataGridView.sln /t:Restore /p:Configuration=Debug
msbuild IndustrialDataGridView.sln /p:Configuration=Debug /t:Build
```

首次还原需要访问 NuGet；之后使用本机 NuGet 缓存。

产物：

```
src\IndustrialDataGridView\bin\Debug\IndustrialDataGridView.dll
src\IndustrialDataGridView.Tests\bin\Debug\IndustrialDataGridView.Tests.dll
src\IndustrialDataGridView.Demo\bin\Debug\IndustrialDataGridView.Demo.exe
```

类库为 **AnyCPU**；Demo 和测试为 **x86**。宿主直接引用构建输出 `src\IndustrialDataGridView\bin\Release\IndustrialDataGridView.dll`。

## 测试

```powershell
pwsh -NoProfile -File .\run-tests.ps1
# 只跑某个用例
pwsh -NoProfile -File .\run-tests.ps1 -Filter "FullyQualifiedName~IndustrialDataGridViewTests"
```

当前 88 个用例全部通过。回归覆盖后台更新与增删/重建、只读列异常、数据源约束（非独立单表被拒绝）、UI 消息响应、空值、锁定列换序、备份恢复与保存重试、迁移回滚、选中通知、字体/Padding、稳定行句柄，以及隔离布局路径的 Demo 窗口排序刷新和逐列显隐；`Tests/ReviewFixTests.cs` 覆盖 2026-12 代码审查的修复项（宿主事件异常不再无限重试、用户列宽不被自动加宽覆盖、锁定列身份不受布局文件影响、Shift+单击多列排序、批次完成回调、`RefreshItem`、报警判定扩展点、宿主最小宽度保留、报警数值判定、`SetRow` 原子性、数组列等值免写、`RefreshItem` 不重复发布行快照）。审核历史文档已清理；当前验证结果以本文和测试结果为准。

脚本先通过 `vswhere` 查找已安装的最新工具，再回退到 PATH；也可指定 `-MSBuildPath` 和 `-VSTestPath`。遇到编译器服务器版本冲突时，加 `-DisableSharedCompilation`。本次验证使用该参数。

## Demo

```powershell
.\src\IndustrialDataGridView.Demo\bin\Debug\IndustrialDataGridView.Demo.exe
```

演示包含：

- 8000 行初始数据，4 Hz 更新可见行；报警状态始终同步全表，保证报警排序使用当前状态；
- 运行时添加行、删除选中行；
- 点击 `Id` / `Name` / `Status` / `Group` 列头排序，Shift+点击追加为多列排序；
- 列对齐示例：`Id`、`Status`、`Unit`、`Group`、`Updated` 居中，`Name`、`Note` 左对齐，数值列右对齐；
- 拖动列头换序，布局自动保存到 `%LOCALAPPDATA%\IndustrialDataGridView.Demo\DemoGrid.layout.json`，下次启动恢复；首次运行兼容读取程序目录里的旧布局；
- 前两列锁定（冻结、始终可见、不可隐藏/换序）；
- 报警列为真时整行使用红色背景、白色前景（`AlarmColumnKey` / `AlarmRowBackColor` / `AlarmRowForeColor`）；选中报警行默认沿用普通选中色，选中状态不会被红色吞掉；
- 保存/加载布局、全部显示、字号 A+/A-/A0；
- **列显隐**按钮打开带勾选项的列菜单：取消勾选隐藏，重新勾选显示；前两列标为“固定”且不可取消，隐藏列也保留在菜单中；
- **Ctrl+↑ / Ctrl+↓ 调字号时自动加宽列头**，保证列头文字完整；自动加宽只影响显示，布局保存的是用户/默认基准宽度，字号恢复后列宽也恢复。
- 状态栏显示行数、可见行、选中数、应用耗时、字号。

## 控件要点

- 列在构造时固定；行上限默认 100000（`RowLimit`，可按实例调整）、列上限 256。
- 控件固定使用 `DataGridView` 虚拟模式：不绑定 `DataSource`，单元格的值在绘制时按需从 `Table` 读取，行数只与 `RowCount` 同步。因此 `DataGridView.Sort(...)`、`SortedColumn`、`DataBoundItem` 不可用；排序用列头点击或 `SortBy`（写入 `Table.DefaultView.Sort`），列头箭头由控件设置。
- 初始行集合用 `ShowRows` 建立；运行时用 `AppendRow` / `InsertRow` / `RemoveRow` 增删。
- `PostCellUpdate` 的行号在投递时解析为稳定目标；`PostUpdates` 整批使用同一份行快照。入队后的插入/删除不会让消息写到其它对象，目标删除、`SetRow` 替换或全量重建后的旧消息会丢弃，并计入 `DroppedUpdateCount`（该计数也包含队列满时的丢弃）。调用方仍需使用当前数据行号投递。
- 后台队列按每批最多 2048 条、8 ms 检查预算消费（正常情况下由时间预算先触发），后续批次通过 UI 定时器调度，为输入和绘制留出消息处理机会；未变化的单元格值不会重复写入，也不会触发重绘。`ApplyUpdates` 的返回值仍包含成功接受的相同值更新。实测投递路径的吞吐从约 3 万条/秒提升到 13–15 万条/秒；1000 行 × 8 列 @ 4 Hz 不再触及 10 万条队列上限。
- 宿主在 `Table.ColumnChanged` 等事件里抛异常时，消费循环**不会**无限重试：异常照常抛给宿主，队列里剩余的更新等下一次投递或句柄重建时继续消费。
- 需要“这一批处理完了”的通知时用 `PostUpdates(updates, completed)`：整批每一条都出队并记账后在 UI 线程回调一次，参数是应用/失败/丢弃条数；空批也会回调。控件未创建句柄或已释放时不会回调。
- 所有数据写入入口将 `null` 统一处理为 `DBNull.Value`。`ShowRows` 先在单表副本中验证类型与约束；数据源必须是独立单表（见[数据源约束](#数据源约束)），不复制关联表数据。只在初始化/隐藏时重建，实时刷新使用增量接口。
- `GetSelectedItems()` / `SelectedItems` / `GetItemAt()` 返回的是行**最近一次绑定**的 `<T>` 对象。`SetCell` / `ApplyUpdates` / `PostUpdates` 只改界面单元格，**不回写这个对象**；宿主只推送单元格值时读到的是旧内容，需要同步时用 `RefreshItem(rowIndex, item)`（只换对象，不写单元格、不使行句柄失效，选中行会补发一次 `SelectionChanged`）或 `SetRow`（整行替换）。
- 行操作期间的 `SelectionChanged` 会合并到对象映射完成之后通知；选中行被 `SetRow` 替换后也会通知新的对象。
- `ColumnStruct.sortable = true` 的列允许点击列头排序：单击按该列排序（再次单击切换方向），**Shift+单击把该列追加为第二排序列**，多列排序不再被下一次单击整条覆盖。宿主也可以用 `SortBy(new[] { new SortDescriptor("Name", true), new SortDescriptor("Value", false) })` 直接设置多列排序。可排序列的 `SortMode` 为 `Programmatic`（表头点击由控件处理），宿主改 `Table.DefaultView.Sort` 仍然有效（控件会同步行数并重绘），下一次列头点击会以当前表达式为准重新开始；`grid.Sort(...)` 在虚拟模式下不可用（框架抛 `InvalidOperationException`）。
- `AlarmColumnKey` 指定报警列；该列为真时整行背景为 `AlarmRowBackColor`（默认红色），前景为 `AlarmRowForeColor`（默认白色，与红底对比清晰）。可用 `IsAlarmRow(dataRowIndex)` 查询。需要多级状态（Warning/Critical 等）时在派生类重写 `IsAlarmValue(object value)`；它在每次绘制单元格时调用，应保持轻量。
- 报警行选中时默认沿用控件普通选中背景/前景；如需“报警红 + 选中深红”的组合，可设置 `AlarmRowSelectedBackColor` / `AlarmRowSelectedForeColor`（默认 `Color.Empty`）。
- 字体变化时按当前字体测量列头文字，自动把列宽扩到可完整显示；列宽基准单独保存，自动加宽不污染布局。运行期修改 `HeaderText` 后可手动调用 `AutoFitColumnHeaders()`。**用户或宿主显式改过宽度的列不会被自动加宽**（样式变化、加载布局都不会撤销“把列拖到比列头文字窄”的选择）；字号或 DPI 变化时该标记清除，重新允许加宽。标记随布局文件保存（`userSized` 字段，缺省按未设置处理）。
- `LockedColumnCount` 指定**列定义顺序的前 N 列**冻结（默认 1）。锁定列固定显示在最左侧、始终可见、不参与换序和隐藏；布局文件只能调整未锁定列的相对顺序，**不能改变哪些列被锁定**。
- 锁定列之间的换序尝试在下一次 UI 消息中恢复，保存布局和关闭控件前也会校正；加载/重置布局时先解冻再排序，之后重新应用锁定状态。
- 布局文件为 v2：列宽按 96 DPI 逻辑像素保存，列顺序按显示顺序保存；加载时按 `DeviceDpi / 96` 缩放。`userSized` 是新增的可选字段，旧文件没有该字段时按“未手动设置”处理。
- `ResetFontSize()` 只恢复默认字号，**保留宿主当前使用的字体族**；构造时的默认字体族优先“微软雅黑”，系统没有该字体时退回系统界面字体。
- 只刷新可见区的调用方在启用排序后应使用 `GetVisibleDataRowIndexes()` 把显示行映射为数据行。
- `ShowRows` / `ClearRows` 仍是全量重建，只能在控件不可见时调用。
- `ShowAllColumns()` 返回 `bool`：没有布局文件或保存成功返回 `true`，保存失败返回 `false`（原因见 `LastLayoutError`）。
- 宿主运行期设置的 `MinimumWidth` 在 `LoadLayout` 之后保留（按 DPI 换算）；`ResetLayout()` 会强制回到列定义值。
- 控件强制的可见性变化（第一列始终可见、锁定列恢复可见）不算用户操作，不会触发去抖保存。

### 当前仍然存在的限制

以下限制来自 `DataGridView` 本身或控件的既定设计，本次没有改动，做法是写清楚而不是绕过去：

- **数据源只能是独立单表**：`Table` 不能加入 `DataSet`，也不能带外键（父表）或 `DataRelation`；写入与读取行对象的操作都会明确拒绝，控件不做跨表校验、不复制关联数据。主从结构请在宿主侧维护后，把当前表移出 `DataSet` 或另建单表投影再交给控件。
- **含表达式列的表不能使用 `SetRow`**：表达式列的 `ReadOnly` 恒为 `true`，`SetRow` 会在写入前的只读列检查中抛 `ArgumentException`；请改用 `SetCell` / `ApplyUpdates` 逐列写入，或用 `RefreshItem` 只替换行对象。`ShowRows`、`SetCell` 与计算列重算不受影响。
- **行上限与内存**：`RowLimit` 默认 100000（`MaxRowCount` 常量），可按实例调整；`MaxColumnCount` 仍是 256。虚拟模式不为每行创建单元格，但数据仍全部在 `Table` 里（每行一个 `DataRow`、装箱的值、对象映射和队列目标），每行约占 40 字节 × 列数：10 万行 × 14 列约 100 MB，10 万行 × 256 列约 1 GB（按改造前 1000×256 约 10 MB 的实测外推，未实测）。需要百万行或按需取数时，应把行来源抽成接口，控件只保留显示索引到数据索引的排列和可见行缓存。
- **可见状态下不能全量重建**：`ShowRows` / `ClearRows` 在控件可见时抛异常。`ShowRows` 的开销主要来自填充 `Table`（逐行类型校验与写入）和建立对象映射，网格侧只同步行数。“刷新按钮重新拉全表”仍需先隐藏控件或窗体。
- **所有行等高**：行高由行模板统一决定，单行或单元格的自定义字体/Padding 不再改变行高。行高变化（字号、DPI、样式）时控件重建行集合，代价与行数成正比（实测 1000 行几毫秒、10 万行约 30 毫秒、100 万行约 200 毫秒），滚动位置和选中内容保留，宿主直接设置的单行/单元格样式会丢失。
- **宿主直接写 `Table` 不会刷新界面**：控件自己的写入（`SetCell` / `ApplyUpdates` / `PostUpdates`）会精确重绘可见单元格；直接改 `Table` 的单元格值本来就不受支持，现在也不会触发重绘。宿主改 `Table.DefaultView.Sort` / `RowFilter` 或直接增删 `Table.Rows` 时行数会同步。
- **运行期不能增删列**：行映射和布局键都建立在“列在构造时固定”上，`EnsureRowMapping` 在列数变化时会明确报错。列集合可变的场景请重建控件实例。
- **不支持单元格编辑**：控件固定 `ReadOnly = true` 与 `EditMode = EditProgrammatically`。宿主若自行打开 `grid.ReadOnly` 与列的 `ReadOnly`，需要自己处理 `BeginEdit` / 校验 / 提交，并注意用户编辑不会回写行对象（用 `RefreshItem` 或 `SetRow` 同步）。
- **冻结行、分组、合计行、合并单元格、行拖拽排序**：`DataGridView` 不提供前四项；行拖拽需要宿主自行打开 `AllowDrop` 并处理鼠标事件。
- **布局文件是 UI 线程同步读写**：`LayoutFile` 赋值后不会自动加载，必须显式调用 `LoadLayout()`；网络盘或慢设备会阻塞界面，建议每个控件使用本地文件。

#### 已接受的残留风险（冻结基线）

以下三类问题只在特定宿主用法下出现，冻结时不做修改，记录在此避免将来重复排查：

- **宿主数据事件抛“数据类异常”时，写入结果与报告不一致**：`Table.ColumnChanged` 等处理器抛出 `ArgumentException` / `DataException` / `FormatException` / `InvalidCastException` / `OverflowException` 时，单元格值已经写入，但 `SetCell` / `ApplyUpdates` 会按失败报告（`FailedCellUpdateCount` 递增）。需要严格失败语义时，请在处理器内自行回滚，或抛出其它异常类型（例如 `InvalidOperationException`，会原样抛给调用方）。
- **`PostUpdates` 的惰性枚举中途抛异常时不会立即消费已入队项**：已入队的更新要等下一次投递或句柄重建才被调度，带完成回调的批次也会相应推迟。生产者应一次性传入 `List` / 数组，避免在枚举过程中抛异常。
- **`RowTemplate.DefaultCellStyle` / `RowTemplate.MinimumHeight` 运行期修改不会自动重算行高**：需要显式调用 `ChangeRowHeight()`。通过 `RowsDefaultCellStyle`、列的 `DefaultCellStyle` 或 `DefaultCellStyle` 修改会自动重算。行高变化时控件会重建行集合。

### 列数量极限评估

> 以下表格是单模式改造前（绑定模式，每行都是真实的 `DataGridViewRow`）的测量，保留作历史参考；改造后没有重测。

控件的硬上限仍是 **256 列**（`MaxColumnCount`）；行上限默认 **100000**（`RowLimit`）。列数增加会总体增加全量重建、行高重算和逐格样式测量的开销，因此 256 列是“允许”的上限，不应直接理解为所有刷新频率下的推荐配置。

以下是审核用机、发布构建、1000 行、约 1100×700 像素窗体中的单次测量结果（3 次取中位数；“滚动”为程序化定位到第 500 行并处理消息）：

| 列数 | `ShowRows`（隐藏状态） | 滚动并处理消息 | 行高重算 | 窗体缩放 |
|---:|---:|---:|---:|---:|
| 14 | 17 毫秒 | 17 毫秒 | 小于 1 毫秒 | 3 毫秒 |
| 64 | 35 毫秒 | 29 毫秒 | 小于 1 毫秒 | 5 毫秒 |
| 128 | 67 毫秒 | 26 毫秒 | 小于 1 毫秒 | 5 毫秒 |
| 192 | 100 毫秒 | 27 毫秒 | 小于 1 毫秒 | 5 毫秒 |
| 256 | 105 毫秒 | 27 毫秒 | 小于 1 毫秒 | 5 毫秒 |

据此给出工程建议：

- **14 至 64 列**：单次全量重建和滚动均在 40 毫秒以内，适合常规实时列表；4 次/秒刷新仍应结合实际更新量在目标机器复测。
- **128 列**：全量重建接近 70 毫秒；增量刷新仍可用，但高频全量重建或极快滚动前应在目标机器复测。
- **192 至 256 列**：建议用于静态展示、低频刷新或初始化时重建；每次全量重建约 100 至 105 毫秒，滚动约 27 毫秒、缩放约 5 毫秒，现场需要按硬件、刷新率和操作频率验收。
- 上表是时间测量，不包含 1000×256 个界面单元格对象和 `DataTable` 数据的内存占用；大列数项目的内存上限仍需在目标机器验证。

这些数字是当前实现的审核用机参考值，不是跨硬件保证；改变行高样式、告警着色、每英寸点数或运行环境后应重新测量。实际项目建议把 **频繁变化的实时列表控制在 128 列以内**，把 **256 列保留给结构稳定、刷新频率较低的展示场景**。

## 审核修复后的接口约定

`TrySetCell` 对越界、类型转换、只读列和约束等可恢复数据错误返回 false 并计入 `FailedCellUpdateCount`；`ApplyUpdates` 和后台消费跳过失败项、继续后续项。`SetCell` 将数据写入失败包装为 `ArgumentException`，原异常保存在 `InnerException`。线程错误、外部破坏行映射及非数据层的宿主程序异常仍会抛出。

`SetRow` 是原子的：存在只读列时在写入前抛出，类型不兼容和约束冲突按 `SetCell` 的方式包装为 `ArgumentException`（原异常在 `InnerException`），宿主事件处理器抛出的异常原样抛出。任何失败都不会留下写了一半的行，行对象映射和行句柄保持调用前的状态。

等值比较先按实际 DataColumn 存储规则转换，覆盖 bool、string、DateTime、Guid、TimeSpan、数值等支持的目标类型；使用 Table.Locale，并保留 DateTimeMode。转换在未绑定的临时行中完成，相等值不试写实际数据表，因此不发送多余的通知；byte[] 按内容比较；object 列保留原对象类型，其中其它数组类型沿用引用语义。

**数据源必须是独立单表。** 加入 `DataSet`、带外键（父表）或 `DataRelation` 的配置不受支持：`ShowRows` / `ClearRows` / `SetCell` / `ApplyUpdates` 明确抛 `InvalidOperationException`，后台消费按失败计数；控件不做跨表校验，也不会写入任何单元格。`ShowRows` 预验证在单表副本中完成，失败会保留原数据、映射和选中。

动态增删表格时，后台生产者可以保存稳定句柄，避免投递前缓存的索引过期：

```csharp
// UI 线程：在确认当前数据行身份时取得句柄。
var row = grid.GetRowHandle(dataRowIndex);
int valueColumn = grid.GetColumnIndex("Value");
// 后台线程：期间插入其它行、删除其它行或排序均不改变目标。
grid.PostCellUpdate(row, valueColumn, latestValue);
```

删除、`SetRow` 替换或全量重建会使旧句柄失效，此后消息计入 `DroppedUpdateCount`；`RefreshItem` 只换对象，不会使句柄失效。投递时已越界的索引是失败；有效目标入队后失效是丢弃，两者含义不同。需要整批完成通知时用 `PostUpdates(updates, completed)`；索引版接口继续保留，调用者负责投递前的行号同步。

派生类重写 `OnSelectionChanged` 时，可通过 `IsUpdatingRows` 跳过行操作期间的中间虚调用；操作结束后会再调用重写方法，公开 `SelectionChanged` 也在映射一致后通知。未选中行替换不再无条件通知。

`AlarmColumnKey` 为空表示关闭报警；非空键必须存在，列类型必须是 bool、数值或 string，否则设置时抛 `ArgumentException` 并保留原配置。数值非零为报警（不取整，NaN 与无穷大也算报警）；字符串使用 `bool.TryParse`，支持 True/False，任意业务状态名称需要宿主转换——派生类重写 `IsAlarmValue` 即可按自己的状态集合判定。普通单元格保留列、行和单元格继承样式；报警选中色仅在显式设置时覆盖。

`LockedColumnCount=0` 合法，但定义中的第一列仍始终可见。列宽、列顺序和显隐修改均去抖保存；自动保存失败后最多额外重试 3 次（1、2、4 秒），关闭时补写。显式 `SaveLayout` 失败返回 false，由调用者决定何时重试。保存使用唯一临时文件与原子替换，失败不会退化为非原子覆盖。加载主文件失败时尝试 `.bak`，成功恢复通过 `LastLayoutWarning` 提示，失败通过 `LastLayoutError` 提示。布局缺失 visible 字段按显示处理，未知列键继续忽略。

布局读写接口仍为 UI 线程同步操作，建议每个控件独占一个本地文件；网络盘或慢设备不保证 UI 延迟。Demo 使用用户本地目录，关闭保存失败会提示；窗口测试在构造时传入临时路径，不读取真实用户布局。成功保存清空 LastLayoutWarning。迁移先解析并备份旧文件，保留当前布局快照，应用成功后才发布新文件；应用或发布失败回滚界面及保存状态，旧文件保留。宿主事件持续抛异常导致回滚也失败时，将两次错误一起报告。旧文件清理失败单独记录警告。

样式改变后的行高/表头重算合并到下一条 UI 消息；测量包含实际继承字体与 Padding。新行创建时立即按最新列、行、交替行和行模板样式初始化高度，不必等待滚动或下一轮消息；模板取奇偶行所需高度的最大值，避免裁剪。行高变化时控件重建行集合，所有行统一使用模板高度。DPI 变化只重新计算宽度和最小宽度，不回放旧显隐/列序。Demo 已按 [Microsoft 的 .NET Framework 高 DPI 配置说明](https://learn.microsoft.com/en-us/dotnet/desktop/winforms/high-dpi-support-in-windows-forms) 启用 PerMonitorV2；真实多显示器 DPI 切换尚未验收。

列结构必须保持固定，不要给控件绑定 `DataSource` 或关闭 `VirtualMode`，增删行须用控件 API；可增加数据约束、设置列 ReadOnly，单表内的表达式列（`DataColumn.Expression`）也会在写入后重算。多列排序用 Shift+单击列头或 `SortBy`（`Table.DefaultView.Sort` 仍然可用，但下一次单击列头会重置为单列排序）；过滤用 `Table.DefaultView.RowFilter`。外部行集合变更会标记映射待检查，同数量换行也会在读取选中对象时明确报错，不再静默返回空集合；这仍不是任意 DataTable/Columns 修改的完整兼容层。允许零列，零列时 SaveLayout 返回 false；format 遵循类型格式化语义，字符串不会因此获得数值格式；非法 alignment 由 WinForms 校验。长文本可启用 `ShowCellToolTips` 或配置 WrapMode/框架自动行高，默认测量仍按单行文本设计。

Demo 的 250ms 定时器仍是 **4Hz 演示配置**，控件没有 4Hz 限制。生产刷新率需要结合实际行列数量和更新量验证。

## 依赖说明

`InternalLog.cs` 是独立解决方案中的日志空实现；原工程中的 `Logger` 未引入。
控件布局依赖 `Newtonsoft.Json`；Demo 和测试通过 `PackageReference` 还原，不提交 `packages/` 目录。
