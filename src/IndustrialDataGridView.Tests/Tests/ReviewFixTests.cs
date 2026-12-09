using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace UniversalUtilities.Tests
{
    /// <summary>
    /// 2026-12 代码审查修复项的回归用例：后台消费循环、列宽尊重用户设置、锁定列身份、
    /// 多列排序、批次完成回调、行对象同步、报警判定扩展点、预验证裁剪、
    /// 报警数值判定、SetRow 原子性、数组列等值免写、行快照发布。
    /// </summary>
    [TestClass]
    public class ReviewFixTests
    {
        private sealed class Grid : IndustrialDataGridView<object[]>
        {
            public Grid() : base(new[] {
                new ColumnStruct { columnName = "Name", columnType = typeof(string), headerText = "名称", width = 100, sortable = true },
                new ColumnStruct { columnName = "Value", columnType = typeof(double), headerText = "值", width = 100, sortable = true },
                new ColumnStruct { columnName = "Alarm", columnType = typeof(bool), headerText = "报警", width = 60 }
            }, Color.Black, Color.Blue) { BindingContext = new BindingContext(); }
            protected override object[] GetRowValues(object[] item) { return item; }
        }

        private sealed class StateGrid : IndustrialDataGridView<object[]>
        {
            public StateGrid() : base(new[] {
                new ColumnStruct { columnName = "State", columnType = typeof(string), width = 100 }
            }, Color.Black, Color.Blue) { BindingContext = new BindingContext(); }
            protected override object[] GetRowValues(object[] item) { return item; }
            // 多级状态：只有 Warning / Critical 算报警。
            protected override bool IsAlarmValue(object value)
            {
                string text = value as string;
                return text == "Warning" || text == "Critical";
            }
        }

        private sealed class CountingTable : DataTable
        {
            public static int RowsCreated;
            public CountingTable(string name) : base(name) { }
            protected override DataTable CreateInstance() { return new CountingTable(TableName); }
            protected override DataRow NewRowFromBuilder(DataRowBuilder builder)
            { RowsCreated++; return base.NewRowFromBuilder(builder); }
        }

        private sealed class ByteGrid : IndustrialDataGridView<object[]>
        {
            public ByteGrid() : base(new[] {
                new ColumnStruct { columnName = "Data", columnType = typeof(byte[]), width = 100 },
                new ColumnStruct { columnName = "Text", columnType = typeof(string), width = 100 },
                new ColumnStruct { columnName = "Num", columnType = typeof(double), width = 100 }
            }, Color.Black, Color.Blue) { BindingContext = new BindingContext(); }
            protected override object[] GetRowValues(object[] item) { return item; }
        }

        private static object[] Row(string name, double value = 1) { return new object[] { name, value, false }; }

        private static void PumpUntil(Func<bool> done)
        {
            var watch = Stopwatch.StartNew();
            while (!done() && watch.ElapsedMilliseconds < 8000) { Application.DoEvents(); Thread.Sleep(5); }
            Assert.IsTrue(done(), "消息处理未达到预期状态");
        }

        private static void WithLayout(Action<Grid, string> action)
        {
            TestHelpers.RunSta(() => {
                string dir = TestHelpers.CreateTempDirectory();
                try { using (var grid = new Grid()) { grid.LayoutFile = Path.Combine(dir, "grid.json"); action(grid, dir); } }
                finally { TestHelpers.DeleteDirectory(dir); }
            });
        }

        private static void ClickHeader(Grid grid, string columnKey, bool append)
        {
            var method = typeof(IndustrialDataGridView<object[]>).GetMethod("ApplyHeaderSort",
                BindingFlags.Instance | BindingFlags.NonPublic);
            method.Invoke(grid, new object[] { grid.Columns[columnKey], append });
        }

        private static string[] Display(Grid grid)
        {
            var result = new List<string>();
            foreach (DataGridViewRow row in grid.Rows)
            {
                var view = row.DataBoundItem as DataRowView;
                if (view != null) result.Add(view["Name"] + "/" + view["Value"]);
            }
            return result.ToArray();
        }

        [TestMethod]
        public void 宿主事件抛异常_消费循环不再无限重试且后续投递可恢复()
        {
            TestHelpers.RunSta(() => { using (var grid = new Grid()) {
                grid.ShowRows(new[] { Row("A") });
                var handle = grid.Handle;
                int thrown = 0, threadExceptions = 0;
                DataColumnChangeEventHandler bad = (s, e) => { thrown++; throw new InvalidOperationException("宿主缺陷"); };
                ThreadExceptionEventHandler onThreadException = (s, e) => threadExceptions++;
                grid.Table.ColumnChanged += bad;
                Application.ThreadException += onThreadException;
                try {
                    for (int i = 0; i < 100; i++) grid.PostCellUpdate(new CellUpdate(0, 1, 5));
                    var watch = Stopwatch.StartNew();
                    while (watch.ElapsedMilliseconds < 600) Application.DoEvents();
                    Assert.AreEqual(1, thrown, "异常逃逸后不应继续重试同一批");
                    Assert.AreEqual(1, threadExceptions);

                    // 去掉坏处理器后，下一次投递应恢复消费剩余队列。
                    grid.Table.ColumnChanged -= bad;
                    grid.PostCellUpdate(new CellUpdate(0, 1, 7));
                    PumpUntil(() => (double)grid.Table.Rows[0][1] == 7);
                } finally { grid.Table.ColumnChanged -= bad; Application.ThreadException -= onThreadException; }
            }});
        }

        [TestMethod]
        public void 用户调窄的列宽_样式变化与加载布局都不再覆盖()
        {
            WithLayout((grid, dir) => {
                grid.ShowRows(new[] { Row("A") });
                var handle = grid.Handle;
                int headerWidth = grid.Columns[0].Width;
                grid.Columns[0].Width = 20;
                Assert.AreEqual(20, grid.Columns[0].Width);

                grid.DefaultCellStyle.Padding = new Padding(1);
                Application.DoEvents();
                Application.DoEvents();
                Assert.AreEqual(20, grid.Columns[0].Width, "样式变化不应把用户调窄的列重新拉宽");

                Assert.IsTrue(grid.SaveLayout());
                StringAssert.Contains(File.ReadAllText(grid.LayoutFile), "\"userSized\": true");
                grid.Columns[0].Width = headerWidth;
                Assert.IsTrue(grid.LoadLayout());
                Assert.AreEqual(20, grid.Columns[0].Width, "加载布局应恢复用户宽度而不是列头文字宽度");

                // 字号变化后重新允许加宽，保证列头仍然能完整显示。
                grid.IncreaseFont();
                grid.IncreaseFont();
                Assert.IsTrue(grid.Columns[0].Width > 20, "字号变化后应重新允许加宽");
            });
        }

        [TestMethod]
        public void 锁定列身份_不受布局文件影响()
        {
            WithLayout((grid, dir) => {
                grid.LockedColumnCount = 2;
                Assert.IsTrue(grid.IsColumnLocked("Name") && grid.IsColumnLocked("Value"));
                File.WriteAllText(grid.LayoutFile, "{\"version\":2,\"dpi\":96,\"columns\":[" +
                    "{\"key\":\"Alarm\",\"visible\":true,\"width\":100}," +
                    "{\"key\":\"Name\",\"visible\":true,\"width\":100}," +
                    "{\"key\":\"Value\",\"visible\":true,\"width\":100}]}");
                Assert.IsTrue(grid.LoadLayout());
                Assert.IsTrue(grid.IsColumnLocked("Name") && grid.IsColumnLocked("Value"), "布局文件不能改变锁定列身份");
                Assert.IsFalse(grid.IsColumnLocked("Alarm"));
                Assert.AreEqual(0, grid.Columns["Name"].DisplayIndex);
                Assert.AreEqual(1, grid.Columns["Value"].DisplayIndex);
                Assert.AreEqual(2, grid.Columns["Alarm"].DisplayIndex, "未锁定列保持文件里的相对顺序");
                Assert.IsTrue(grid.Columns["Name"].Frozen && grid.Columns["Value"].Frozen);
                Assert.IsFalse(grid.Columns["Alarm"].Frozen);
            });
        }

        [TestMethod]
        public void 多列排序_Shift追加且单击重置()
        {
            TestHelpers.RunSta(() => { using (var grid = new Grid()) {
                grid.ShowRows(new[] { Row("B", 2), Row("A", 2), Row("A", 1) });
                var handle = grid.Handle;
                Application.DoEvents();

                ClickHeader(grid, "Name", false);
                CollectionAssert.AreEqual(new[] { "A/2", "A/1", "B/2" }, Display(grid));
                Assert.AreEqual("Name", grid.SortedColumn.Name);

                ClickHeader(grid, "Value", true);
                CollectionAssert.AreEqual(new[] { "A/1", "A/2", "B/2" }, Display(grid), "Shift+单击应追加为第二排序列");
                StringAssert.Contains(grid.Table.DefaultView.Sort, "Name");
                StringAssert.Contains(grid.Table.DefaultView.Sort, "Value");

                ClickHeader(grid, "Value", true);
                CollectionAssert.AreEqual(new[] { "A/2", "A/1", "B/2" }, Display(grid), "再次 Shift+单击应切换该列方向");

                ClickHeader(grid, "Name", false);
                CollectionAssert.AreEqual(new[] { "A/2", "A/1", "B/2" }, Display(grid));
                ClickHeader(grid, "Name", false);
                CollectionAssert.AreEqual(new[] { "B/2", "A/2", "A/1" }, Display(grid), "单击唯一排序列应切换方向");

                ClickHeader(grid, "Value", false);
                CollectionAssert.AreEqual(new[] { "A/1", "B/2", "A/2" }, Display(grid), "单击其它列应重置为单列排序");

                grid.SortBy(new[] { new SortDescriptor("Name", true), new SortDescriptor("Value", false) });
                CollectionAssert.AreEqual(new[] { "A/2", "A/1", "B/2" }, Display(grid));
                Assert.AreEqual("Name", grid.SortedColumn.Name);
                TestHelpers.AssertThrows<ArgumentException>(() => grid.SortBy(new[] { new SortDescriptor("Alarm", true) }));
                TestHelpers.AssertThrows<ArgumentException>(() => grid.SortBy(new SortDescriptor[0]));
            }});
        }

        [TestMethod]
        public void 批次完成回调_记账后回调一次且空批也回调()
        {
            TestHelpers.RunSta(() => { using (var grid = new Grid()) {
                grid.ShowRows(new[] { Row("A"), Row("B") });
                var handle = grid.Handle;
                int calls = 0;
                PostBatchResult result = default(PostBatchResult);
                grid.PostUpdates(new[] { new CellUpdate(0, 1, 5), new CellUpdate(1, 1, 6), new CellUpdate(9, 1, 7) },
                    r => { calls++; result = r; });
                PumpUntil(() => calls > 0);
                Assert.AreEqual(1, calls);
                Assert.AreEqual(2, result.Applied);
                Assert.AreEqual(1, result.Failed);
                Assert.AreEqual(0, result.Dropped);
                Assert.AreEqual(5.0, (double)grid.Table.Rows[0][1]);
                Assert.AreEqual(6.0, (double)grid.Table.Rows[1][1]);

                calls = 0;
                grid.PostUpdates(null, r => { calls++; result = r; });
                PumpUntil(() => calls > 0);
                Assert.AreEqual(1, calls);
                Assert.AreEqual(0, result.Applied + result.Failed + result.Dropped);
            }});
        }

        [TestMethod]
        public void RefreshItem_只换对象不改单元格且句柄仍有效()
        {
            TestHelpers.RunSta(() => { using (var grid = new Grid()) {
                var a = Row("A");
                grid.ShowRows(new[] { a, Row("B") });
                var handle = grid.Handle;
                grid.ClearSelection();
                grid.Rows[0].Selected = true;
                int events = 0;
                grid.SelectionChanged += (s, e) => events++;
                var rowHandle = grid.GetRowHandle(0);

                var fresh = Row("A2");
                grid.RefreshItem(0, fresh);
                Assert.AreSame(fresh, grid.GetItemAt(0));
                Assert.AreSame(fresh, grid.GetSelectedItems()[0]);
                Assert.AreEqual(1, events, "选中行的对象变化应通知一次");
                Assert.AreEqual("A", grid.Table.Rows[0][0], "单元格不应被改写");

                grid.PostCellUpdate(rowHandle, 1, 9.0);
                PumpUntil(() => (double)grid.Table.Rows[0][1] == 9.0);
                Assert.AreEqual(0L, grid.DroppedUpdateCount, "RefreshItem 不应使行句柄失效");
                TestHelpers.AssertThrows<ArgumentOutOfRangeException>(() => grid.RefreshItem(5, Row("X")));
            }});
        }

        [TestMethod]
        public void ResetFontSize_保留宿主字体族()
        {
            TestHelpers.RunSta(() => { using (var grid = new Grid()) using (var custom = new Font("Consolas", 12f)) {
                grid.Font = custom;
                grid.ResetFontSize();
                Assert.AreEqual("Consolas", grid.Font.Name, "只应恢复字号，不应改掉宿主字体族");
                Assert.AreEqual((double)IndustrialDataGridView<object[]>.DefaultFontSize, (double)grid.Font.SizeInPoints, 0.001);
            }});
        }

        [TestMethod]
        public void IsAlarmValue_派生类可实现多级状态()
        {
            TestHelpers.RunSta(() => { using (var grid = new StateGrid()) {
                grid.ShowRows(new[] { new object[] { "Normal" }, new object[] { "Warning" }, new object[] { "Critical" } });
                grid.AlarmColumnKey = "State";
                Assert.IsFalse(grid.IsAlarmRow(0));
                Assert.IsTrue(grid.IsAlarmRow(1));
                Assert.IsTrue(grid.IsAlarmRow(2));
                grid.SetCell(0, 0, "Warning");
                Assert.IsTrue(grid.IsAlarmRow(0), "状态变化后应重新判定");
            }});
        }

        [TestMethod]
        public void ShowAllColumns_保存失败返回false()
        {
            WithLayout((grid, dir) => {
                grid.HideColumn("Value");
                Assert.IsTrue(grid.ShowAllColumns());
                Assert.IsTrue(grid.ShownInColumns("Value"));

                string blocked = Path.Combine(dir, "blocked.json");
                Directory.CreateDirectory(blocked);
                grid.LayoutFile = blocked;
                Assert.IsFalse(grid.ShowAllColumns(), "保存失败应返回 false");
                Assert.IsNotNull(grid.LastLayoutError);

                grid.LayoutFile = null;
                Assert.IsTrue(grid.ShowAllColumns(), "未设置布局文件时只改界面并返回 true");
            });
        }

        [TestMethod]
        public void 第0列隐藏的布局_加载后不再排程保存()
        {
            WithLayout((grid, dir) => {
                grid.LayoutFile = Path.Combine(dir, "first-hidden.json");
                // 锁定列数为 0 时，第一列的“强制可见”完全由 ForceFirstColumnVisible 承担。
                grid.LockedColumnCount = 0;
                Assert.IsTrue(grid.SaveLayout());
                File.WriteAllText(grid.LayoutFile, "{\"version\":2,\"dpi\":96,\"columns\":[" +
                    "{\"key\":\"Name\",\"visible\":false,\"width\":100}," +
                    "{\"key\":\"Value\",\"visible\":true,\"width\":100}," +
                    "{\"key\":\"Alarm\",\"visible\":true,\"width\":60}]}");
                Assert.IsTrue(grid.LoadLayout());
                Assert.IsTrue(grid.Columns[0].Visible, "第一列始终强制可见");

                var field = typeof(IndustrialDataGridView<object[]>).GetField("columnWidthSavePending",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.IsFalse((bool)field.GetValue(grid), "控件强制的可见性变化不应触发去抖保存");
            });
        }

        [TestMethod]
        public void ShowRows_只导入被引用的父表行且悬空引用仍然报错()
        {
            TestHelpers.RunSta(() => { using (var grid = new Grid()) using (var ds = new DataSet()) {
                grid.Table.TableName = "Child";
                ds.Tables.Add(grid.Table);
                var parent = new CountingTable("Parent");
                parent.Columns.Add("Name", typeof(string));
                parent.PrimaryKey = new[] { parent.Columns[0] };
                for (int i = 0; i < 20000; i++) parent.Rows.Add("P" + i);
                ds.Tables.Add(parent);
                ds.Relations.Add("fk", parent.Columns[0], grid.Table.Columns[0]);

                CountingTable.RowsCreated = 0;
                grid.ShowRows(new[] { Row("P7") });
                Assert.AreEqual(1, CountingTable.RowsCreated, "只应导入被新行引用到的父表行");
                Assert.AreEqual("P7", grid.Table.Rows[0][0]);
                Assert.AreEqual(20000, parent.Rows.Count, "源表不应被改动");

                CountingTable.RowsCreated = 0;
                TestHelpers.AssertThrows<ConstraintException>(() => grid.ShowRows(new[] { Row("Missing") }));
                Assert.AreEqual(0, CountingTable.RowsCreated, "悬空引用不需要导入任何父行就应该失败");
                Assert.AreEqual("P7", grid.Table.Rows[0][0], "失败时保留原数据");
            }});
        }

        [TestMethod]
        public void 宿主设置的最小宽度_加载布局后保留()
        {
            WithLayout((grid, dir) => {
                grid.Columns[1].MinimumWidth = 77;
                Assert.IsTrue(grid.SaveLayout());
                Assert.IsTrue(grid.LoadLayout());
                Assert.AreEqual(77, grid.Columns[1].MinimumWidth, "加载布局不应丢掉宿主设置的最小宽度");
                Assert.IsTrue(grid.ResetLayout());
                Assert.AreEqual(5, grid.Columns[1].MinimumWidth, "重置布局应回到列定义");
            });
        }

        [TestMethod]
        public void 报警数值判定_小数偏差与大数都按非零处理()
        {
            TestHelpers.RunSta(() => { using (var grid = new Grid()) {
                grid.ShowRows(new[] { Row("A", 0) });
                grid.AlarmColumnKey = "Value";
                Assert.IsFalse(grid.IsAlarmRow(0));

                grid.SetCell(0, 1, 0.4); Assert.IsTrue(grid.IsAlarmRow(0), "0.4 不应被取整成 0");
                grid.SetCell(0, 1, 0.5); Assert.IsTrue(grid.IsAlarmRow(0), "0.5 不应被取整成 0");
                grid.SetCell(0, 1, -0.4); Assert.IsTrue(grid.IsAlarmRow(0), "-0.4 不应被取整成 0");
                grid.SetCell(0, 1, 1e30); Assert.IsTrue(grid.IsAlarmRow(0), "超出 long 范围的大数不应被当成不报警");
                grid.SetCell(0, 1, double.NaN); Assert.IsTrue(grid.IsAlarmRow(0));
                grid.SetCell(0, 1, 0.0); Assert.IsFalse(grid.IsAlarmRow(0));
            }});
        }

        [TestMethod]
        public void SetRow_只读列失败时行与映射保持原样()
        {
            TestHelpers.RunSta(() => { using (var grid = new Grid()) {
                var a = Row("A");
                grid.ShowRows(new[] { a, Row("B") });
                grid.Table.Columns[1].ReadOnly = true;

                var ex = TestHelpers.AssertThrows<ArgumentException>(() => grid.SetRow(0, Row("X", 99)));
                Assert.IsInstanceOfType<ReadOnlyException>(ex.InnerException);
                Assert.AreEqual("A", grid.Table.Rows[0][0], "只读列之前的列不应被写入");
                Assert.AreEqual(1.0, (double)grid.Table.Rows[0][1]);
                Assert.IsFalse(grid.Table.Rows[0].HasVersion(DataRowVersion.Proposed), "失败后行不应停在编辑态");
                Assert.AreSame(a, grid.GetItemAt(0));

                grid.Table.AcceptChanges();
                Assert.AreEqual("A", grid.Table.Rows[0][0], "AcceptChanges 不应提交写了一半的行");
            }});
        }

        [TestMethod]
        public void SetRow_宿主事件中断写入时回滚已写入的列()
        {
            TestHelpers.RunSta(() => { using (var grid = new Grid()) {
                var a = Row("A");
                grid.ShowRows(new[] { a });
                // 第三个字段才抛异常：前两个字段已经写入，行停在编辑态。
                DataColumnChangeEventHandler bad = (s, e) => { if (e.Column.ColumnName == "Alarm") throw new InvalidOperationException("宿主缺陷"); };
                grid.Table.ColumnChanged += bad;
                try { TestHelpers.AssertThrows<InvalidOperationException>(() => grid.SetRow(0, Row("X", 99))); }
                finally { grid.Table.ColumnChanged -= bad; }

                Assert.AreEqual("A", grid.Table.Rows[0][0]);
                Assert.AreEqual(1.0, (double)grid.Table.Rows[0][1]);
                Assert.IsFalse(grid.Table.Rows[0].HasVersion(DataRowVersion.Proposed), "失败后行不应停在编辑态");
                Assert.AreSame(a, grid.GetItemAt(0));

                grid.SetRow(0, Row("Y", 2));
                Assert.AreEqual("Y", grid.Table.Rows[0][0], "回滚后应能正常整行替换");
                Assert.AreEqual(2.0, (double)grid.Table.Rows[0][1]);
            }});
        }

        [TestMethod]
        public void SetRow_类型或约束失败时包装异常且行不变()
        {
            TestHelpers.RunSta(() => { using (var grid = new Grid()) {
                var a = Row("A"); var b = Row("B");
                grid.ShowRows(new[] { a, b });

                var typeError = TestHelpers.AssertThrows<ArgumentException>(() => grid.SetRow(0, new object[] { "X", "abc", false }));
                Assert.IsInstanceOfType<ArgumentException>(typeError.InnerException);
                Assert.AreEqual("A", grid.Table.Rows[0][0]);
                Assert.AreSame(a, grid.GetItemAt(0));

                grid.Table.Columns[0].Unique = true;
                var constraintError = TestHelpers.AssertThrows<ArgumentException>(() => grid.SetRow(1, Row("A")));
                Assert.IsInstanceOfType<ConstraintException>(constraintError.InnerException);
                Assert.AreEqual("B", grid.Table.Rows[1][0]);
                Assert.IsFalse(grid.Table.Rows[1].HasVersion(DataRowVersion.Proposed));
                Assert.AreSame(b, grid.GetItemAt(1));
            }});
        }

        [TestMethod]
        public void 数组列_内容相同的写入不再重复通知()
        {
            TestHelpers.RunSta(() => { using (var grid = new ByteGrid()) {
                grid.ShowRows(new[] { new object[] { new byte[] { 1, 2, 3 }, "t", 1.0 } });
                var handle = grid.Handle;
                int changed = 0;
                grid.Table.ColumnChanged += (s, e) => changed++;

                grid.SetCell(0, 0, new byte[] { 1, 2, 3 });
                grid.SetCell(0, 0, new byte[] { 1, 2, 3 });
                Assert.AreEqual(0, changed, "内容相同的数组不应触发 ColumnChanged");

                Assert.AreEqual(2, grid.ApplyUpdates(new[] { new CellUpdate(0, 0, new byte[] { 1, 2, 3 }), new CellUpdate(0, 1, "t") }));
                Assert.AreEqual(0, changed);

                // 后台队列按入队顺序消费：文本列生效时，前面的数组更新已经处理过。
                grid.PostCellUpdate(new CellUpdate(0, 0, new byte[] { 1, 2, 3 }));
                grid.PostCellUpdate(new CellUpdate(0, 1, "u"));
                PumpUntil(() => (string)grid.Table.Rows[0][1] == "u");
                Assert.AreEqual(1, changed, "后台投递的相同内容数组不应触发 ColumnChanged");

                grid.SetCell(0, 0, new byte[] { 1, 2, 4 });
                Assert.AreEqual(2, changed, "内容不同的数组仍应写入");
            }});
        }

        [TestMethod]
        public void RefreshItem_不重新发布行更新目标快照()
        {
            TestHelpers.RunSta(() => { using (var grid = new Grid()) {
                grid.ShowRows(new[] { Row("A") });
                // 快照改为版本号惰性发布：投递解析时才按需复制。这里显式取一次快照来比较引用。
                var snapshot = typeof(IndustrialDataGridView<object[]>).GetMethod("GetRowTargetsSnapshot",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                object before = snapshot.Invoke(grid, null);

                grid.RefreshItem(0, Row("A2"));
                Assert.AreSame(before, snapshot.Invoke(grid, null), "行更新目标没有变化时不应复制快照");

                grid.SetRow(0, Row("A3"));
                Assert.AreNotSame(before, snapshot.Invoke(grid, null), "整行替换使旧句柄失效，必须发布新快照");
            }});
        }
    }
}
