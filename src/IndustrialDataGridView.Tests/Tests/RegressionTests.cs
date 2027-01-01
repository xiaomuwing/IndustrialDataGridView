using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UniversalUtilities;
using IndustrialDataGridView.Demo;

namespace UniversalUtilities.Tests
{
    [TestClass]
    public class RegressionTests
    {
        private sealed class Grid : IndustrialDataGridView<object[]>
        {
            public Grid() : base(new[]
            {
                new ColumnStruct { columnName = "Name", columnType = typeof(string), sortable = true },
                new ColumnStruct { columnName = "Value", columnType = typeof(double) },
                new ColumnStruct { columnName = "Alarm", columnType = typeof(bool), sortable = true }
            }, Color.Black, Color.Blue)
            {
                BindingContext = new BindingContext();
            }

            protected override object[] GetRowValues(object[] item) { return item; }
        }

        private static object[] Row(string name, object value = null)
        {
            return new object[] { name, value ?? 1.0, false };
        }

        private static void PumpUntil(Func<bool> done)
        {
            var watch = Stopwatch.StartNew();
            while (!done() && watch.ElapsedMilliseconds < 10000)
            {
                Application.DoEvents();
                Thread.Sleep(1);
            }
            Assert.IsTrue(done(), "UI 消息处理后未达到期望状态");
        }

        private static string[] Order(Grid grid)
        {
            return grid.Columns.Cast<DataGridViewColumn>().OrderBy(c => c.DisplayIndex).Select(c => c.Name).ToArray();
        }

        [TestMethod]
        public void 排队更新_插入删除和排序后仍写入原对象()
        {
            TestHelpers.RunSta(() =>
            {
                using (var grid = new Grid())
                {
                    grid.ShowRows(new[] { Row("A"), Row("B"), Row("C") });
                    var handle = grid.Handle;
                    var producer = new Thread(() => grid.PostCellUpdate(new CellUpdate(1, 1, 99.0)));
                    producer.Start();
                    producer.Join();
                    grid.RemoveRow(0);
                    grid.InsertRow(0, Row("X"));
                    grid.InsertRow(0, Row("Y"));
                    grid.SortBy(new[] { new SortDescriptor("Name", false) });
                    PumpUntil(() => (double)grid.Table.Rows[2]["Value"] == 99.0);
                    Assert.AreEqual("B", grid.Table.Rows[2]["Name"]);
                    Assert.AreEqual(1.0, grid.Table.Rows[3]["Value"]);
                    Assert.AreEqual(0L, grid.FailedCellUpdateCount);
                }
            });
        }

        [TestMethod]
        public void 排队更新_删除替换重建和清空后旧消息不污染新行()
        {
            TestHelpers.RunSta(() =>
            {
                using (var grid = new Grid())
                {
                    grid.ShowRows(new[] { Row("A") });
                    grid.PostCellUpdate(new CellUpdate(0, 1, 99.0));
                    grid.RemoveRow(0);
                    grid.AppendRow(Row("B"));
                    grid.PostCellUpdate(new CellUpdate(0, 1, 98.0));
                    grid.SetRow(0, Row("C"));
                    grid.PostCellUpdate(new CellUpdate(0, 1, 97.0));
                    grid.ShowRows(new[] { Row("D") });
                    grid.PostCellUpdate(new CellUpdate(0, 1, 96.0));
                    grid.ClearRows();
                    grid.AppendRow(Row("E"));
                    // 同时覆盖句柄创建前投递。
                    var handle = grid.Handle;
                    PumpUntil(() => grid.DroppedUpdateCount == 4);
                    Assert.AreEqual(1.0, grid.Table.Rows[0]["Value"]);
                    grid.PostCellUpdate(new CellUpdate(0, 1, 2.0));
                    PumpUntil(() => (double)grid.Table.Rows[0]["Value"] == 2.0);
                }
            });
        }

        [TestMethod]
        public void 排队更新_长队列消费期间允许其它UI回调执行()
        {
            TestHelpers.RunSta(() =>
            {
                using (var grid = new Grid())
                {
                    grid.ShowRows(new[] { Row("A", -1.0) });
                    var handle = grid.Handle;
                    const int count = 10000;
                    for (int i = 0; i < count; i++)
                    {
                        grid.PostCellUpdate(new CellUpdate(0, 1, (double)i));
                    }
                    double valueAtOtherCallback = -2;
                    double valueAtTimerTick = -2;
                    grid.BeginInvoke(new Action(() => valueAtOtherCallback = (double)grid.Table.Rows[0][1]));
                    using (var heartbeat = new System.Windows.Forms.Timer { Interval = 1 })
                    {
                        heartbeat.Tick += (s, e) =>
                        {
                            if (valueAtTimerTick == -2) valueAtTimerTick = (double)grid.Table.Rows[0][1];
                        };
                        heartbeat.Start();
                        PumpUntil(() => (double)grid.Table.Rows[0][1] == count - 1);
                    }
                    Assert.IsTrue(valueAtOtherCallback >= -1 && valueAtOtherCallback < count - 1,
                        "不能等到整条队列消费完才处理其它 UI 工作");
                    Assert.IsTrue(valueAtTimerTick >= -1 && valueAtTimerTick < count - 1,
                        "消费队列时必须允许普通 Windows 定时消息运行，不能只让出 BeginInvoke 队列");
                    Assert.AreEqual(0L, grid.DroppedUpdateCount);
                    Assert.AreEqual(0L, grid.FailedCellUpdateCount);
                }
            });
        }

        [TestMethod]
        public void 相同值更新_不重复触发绑定通知且保持成功计数()
        {
            TestHelpers.RunSta(() =>
            {
                using (var grid = new Grid())
                {
                    grid.ShowRows(new[] { Row("A") });
                    int notifications = 0;
                    grid.Table.DefaultView.ListChanged += (s, e) => notifications++;
                    var updates = Enumerable.Range(0, 10000).Select(i => new CellUpdate(0, 1, 1.0)).ToArray();
                    Assert.AreEqual(updates.Length, grid.ApplyUpdates(updates));
                    Assert.AreEqual(0, notifications);
                    grid.SetCell(0, 1, 2.0);
                    Assert.AreEqual(1, notifications);
                }
            });
        }

        [TestMethod]
        public void 空值_单元格整行和后台写入都能清除旧值()
        {
            TestHelpers.RunSta(() =>
            {
                using (var grid = new Grid())
                {
                    grid.ShowRows(new[] { Row("A") });
                    Assert.IsTrue(grid.TrySetCell(0, "Value", null));
                    Assert.AreEqual(DBNull.Value, grid.Table.Rows[0]["Value"]);
                    grid.SetCell(0, "Alarm", null);
                    Assert.AreEqual(DBNull.Value, grid.Table.Rows[0]["Alarm"]);
                    grid.SetRow(0, new object[] { null, null, null });
                    Assert.IsTrue(grid.Table.Rows[0].ItemArray.All(v => v == DBNull.Value));
                    grid.SetCell(0, 1, 3.0);
                    var handle = grid.Handle;
                    grid.PostCellUpdate(new CellUpdate(0, 1, null));
                    PumpUntil(() => grid.Table.Rows[0].IsNull(1));
                    Assert.AreEqual(0L, grid.FailedCellUpdateCount);
                }
            });
        }

        [TestMethod]
        public void 锁定列_内部换序不会重入异常且消息完成后恢复()
        {
            TestHelpers.RunSta(() =>
            {
                using (var grid = new Grid())
                {
                    grid.LockedColumnCount = 2;
                    grid.Columns[1].DisplayIndex = 0;
                    var handle = grid.Handle;
                    PumpUntil(() => grid.Columns[0].DisplayIndex == 0);
                    grid.Columns[1].DisplayIndex = 0;
                    PumpUntil(() => grid.Columns[0].DisplayIndex == 0);
                    CollectionAssert.AreEqual(new[] { "Name", "Value", "Alarm" }, Order(grid));
                    Assert.IsTrue(grid.Columns[0].Frozen && grid.Columns[1].Frozen);
                    Assert.IsFalse(grid.Columns[2].Frozen);
                }
            });
        }

        [TestMethod]
        public void 布局_锁定边界改变后仍可加载和重置()
        {
            TestHelpers.RunSta(() =>
            {
                string dir = TestHelpers.CreateTempDirectory();
                try
                {
                    string path = Path.Combine(dir, "layout.json");
                    using (var grid = new Grid())
                    {
                        grid.LayoutFile = path;
                        grid.Columns[2].DisplayIndex = 1;
                        Assert.IsTrue(grid.SaveLayout());
                        grid.LockedColumnCount = 2;
                        Assert.IsTrue(grid.ResetLayout());
                        CollectionAssert.AreEqual(new[] { "Name", "Value", "Alarm" }, Order(grid));
                        // 用当前冻结边界不同的历史文件验证加载：锁定列固定为列定义顺序的前 N 列，
                        // 文件只能调整未锁定列的相对顺序，不能改变“哪些列被锁定”。
                        File.WriteAllText(path, "{\"version\":2,\"dpi\":96,\"columns\":[{\"key\":\"Name\",\"visible\":true,\"width\":100},{\"key\":\"Alarm\",\"visible\":true,\"width\":100},{\"key\":\"Value\",\"visible\":true,\"width\":100}]}");
                        Assert.IsTrue(grid.LoadLayout(), grid.LastLayoutError);
                        CollectionAssert.AreEqual(new[] { "Name", "Value", "Alarm" }, Order(grid));
                        Assert.IsTrue(grid.Columns[0].Frozen);
                        Assert.IsTrue(grid.Columns[1].Frozen);
                        Assert.IsFalse(grid.Columns[2].Frozen);
                        Assert.IsTrue(grid.IsColumnLocked("Name"));
                        Assert.IsTrue(grid.IsColumnLocked("Value"));
                        Assert.IsFalse(grid.IsColumnLocked("Alarm"));
                        Assert.IsTrue(grid.ResetLayout());
                    }
                }
                finally { TestHelpers.DeleteDirectory(dir); }
            });
        }

        [TestMethod]
        public void 列换序后立即关闭_仍保存正确布局()
        {
            TestHelpers.RunSta(() =>
            {
                string dir = TestHelpers.CreateTempDirectory();
                try
                {
                    string path = Path.Combine(dir, "layout.json");
                    using (var grid = new Grid())
                    {
                        grid.LayoutFile = path;
                        grid.Columns[2].DisplayIndex = 1;
                    }
                    using (var restored = new Grid())
                    {
                        restored.LayoutFile = path;
                        Assert.IsTrue(restored.LoadLayout());
                        CollectionAssert.AreEqual(new[] { "Name", "Alarm", "Value" }, Order(restored));
                    }
                    using (var grid = new Grid())
                    {
                        grid.LayoutFile = path;
                        grid.LockedColumnCount = 2;
                        var handle = grid.Handle;
                        grid.Columns[1].DisplayIndex = 0;
                    }
                    using (var restored = new Grid())
                    {
                        restored.LayoutFile = path;
                        Assert.IsTrue(restored.LoadLayout());
                        CollectionAssert.AreEqual(new[] { "Name", "Value", "Alarm" }, Order(restored));
                    }
                }
                finally { TestHelpers.DeleteDirectory(dir); }
            });
        }

        [TestMethod]
        public void 全量加载_类型转换失败时保留原表对象映射和选中状态()
        {
            TestHelpers.RunSta(() =>
            {
                using (var grid = new Grid())
                {
                    object[] original = Row("A");
                    grid.ShowRows(new[] { original, Row("B") });
                    var handle = grid.Handle;
                    grid.ClearSelection();
                    grid.Rows[0].Selected = true;
                    DataTable table = grid.Table;
                    Assert.ThrowsExactly<ArgumentException>(() => grid.ShowRows(new[] { Row("X"), Row("Y", "bad") }));
                    Assert.AreSame(table, grid.Table);
                    Assert.IsNull(grid.DataSource, "虚拟模式不绑定数据源");
                    Assert.AreEqual(2, grid.RowCount, "失败的重建不应改变行数");
                    Assert.AreEqual(2, grid.Table.Rows.Count);
                    Assert.AreSame(original, grid.GetItemAt(0));
                    Assert.AreSame(original, grid.GetSelectedItems().Single());
                    Assert.AreEqual("A", grid.Table.Rows[0][0]);
                }
            });
        }

        [TestMethod]
        public void 全量加载_约束失败时保留原数据()
        {
            TestHelpers.RunSta(() =>
            {
                using (var grid = new Grid())
                {
                    grid.ShowRows(new[] { Row("A"), Row("B") });
                    grid.Table.Columns["Name"].Unique = true;
                    Assert.ThrowsExactly<ConstraintException>(() => grid.ShowRows(new[] { Row("X"), Row("X") }));
                    Assert.AreEqual(2, grid.Table.Rows.Count);
                    Assert.AreEqual("A", grid.Table.Rows[0][0]);
                    grid.ShowRows(new[] { Row("X"), Row("Y") });
                    Assert.AreEqual("X", grid.Table.Rows[0][0]);
                }
            });
        }

        [TestMethod]
        public void 选中事件_删除和替换完成后通知最终对象()
        {
            TestHelpers.RunSta(() =>
            {
                using (var grid = new Grid())
                {
                    object[] second = Row("B");
                    grid.ShowRows(new[] { Row("A"), second, Row("C") });
                    var handle = grid.Handle;
                    grid.ClearSelection();
                    grid.Rows[0].Selected = true;
                    var observed = new List<object[][]>();
                    grid.SelectionChanged += (s, e) => observed.Add(grid.GetSelectedItems().ToArray());
                    grid.RemoveRow(0);
                    Assert.IsTrue(observed.Count > 0);
                    Assert.IsTrue(observed.All(items => items.Length == 1 && ReferenceEquals(items[0], second)));
                    object[] replacement = Row("NEW");
                    grid.SetRow(0, replacement);
                    Assert.AreSame(replacement, observed.Last().Single());
                    grid.ClearRows();
                    Assert.AreEqual(0, observed.Last().Length);
                }
            });
        }

        [TestMethod]
        public void 增删行与行高变化_选中内容跟随原对象()
        {
            TestHelpers.RunSta(() =>
            {
                using (var form = new Form { Width = 640, Height = 420, ShowInTaskbar = false, Opacity = 0 })
                using (var grid = new Grid { Dock = DockStyle.Fill })
                using (var largeFont = new Font("Arial", 40f))
                {
                    var rows = new List<object[]>();
                    for (int i = 0; i < 60; i++) rows.Add(Row("R" + i));
                    object[] second = rows[1];
                    form.Controls.Add(grid);
                    grid.ShowRows(rows);
                    form.Show();
                    Application.DoEvents();
                    grid.ClearSelection();
                    grid.Rows[1].Selected = true;
                    Assert.AreSame(second, grid.GetSelectedItems().Single());

                    grid.InsertRow(0, Row("X"));
                    Assert.AreSame(second, grid.GetSelectedItems().Single(), "插入行后选中内容应跟随原对象");

                    grid.RemoveRow(0);
                    Assert.AreSame(second, grid.GetSelectedItems().Single(), "删除其它行后选中内容应跟随原对象");

                    grid.FirstDisplayedScrollingRowIndex = 20;
                    grid.Font = largeFont;
                    Application.DoEvents();
                    Assert.AreSame(second, grid.GetSelectedItems().Single(), "行高变化重建行集合后选中内容应保留");
                    Assert.AreEqual(20, grid.FirstDisplayedScrollingRowIndex, "行高变化重建行集合后滚动位置应保留");
                    form.Close();
                }
            });
        }

        [TestMethod]
        public void 宿主直接改视图过滤_行数与取值跟随()
        {
            TestHelpers.RunSta(() =>
            {
                using (var grid = new Grid())
                {
                    grid.ShowRows(new[] { Row("A", 1.0), Row("B", 2.0), Row("C", 3.0) });
                    var handle = grid.Handle;
                    grid.Table.DefaultView.RowFilter = "Value > 1.5";
                    Assert.AreEqual(2, grid.RowCount, "宿主改 RowFilter 后行数应同步");
                    Assert.AreEqual("B", (string)grid.Rows[0].Cells[0].Value, "取值按视图顺序");
                    grid.Table.DefaultView.RowFilter = "";
                    Assert.AreEqual(3, grid.RowCount);
                    Assert.AreEqual("A", (string)grid.Rows[0].Cells[0].Value);
                }
            });
        }

        [TestMethod]
        public void 缩小字号_所有行统一应用当前高度()
        {
            TestHelpers.RunSta(() =>
            {
                using (var form = new Form { Width = 640, Height = 420, ShowInTaskbar = false, Opacity = 0 })
                using (var grid = new Grid { Dock = DockStyle.Fill })
                using (var largeFont = new Font("Arial", 60f))
                {
                    form.Controls.Add(grid);
                    grid.Font = largeFont;
                    grid.ShowRows(Enumerable.Range(0, 100).Select(i => Row("R" + i)).ToArray());
                    form.Show();
                    Application.DoEvents();
                    int oldHeight = grid.Rows[99].Height;
                    Assert.AreEqual(grid.RowTemplate.Height, oldHeight, "行高由行模板统一决定");
                    grid.ResetFontSize();
                    Application.DoEvents();
                    Assert.IsTrue(grid.Rows[99].Height < oldHeight, "字号缩小后行高应随之变小");
                    Assert.IsTrue(grid.Rows.Cast<DataGridViewRow>().All(r => r.Height == grid.RowTemplate.Height),
                        "行高变化后重建行集合，所有行统一使用模板高度");
                    form.Close();
                }
            });
        }

        [TestMethod]
        public void Demo只刷新可见区_屏外报警始终同步且排序正确()
        {
            TestHelpers.RunSta(() =>
            {
                var rows = DemoRows.CreateMany(500);
                using (var grid = new DemoGrid())
                {
                    grid.ShowRows(rows);
                    int[] liveColumns = new[] { "Value", "Engineering", "Max", "Min", "Average", "Count", "Alert", "Updated" }
                        .Select(grid.GetColumnIndex).ToArray();
                    int[] visible = Enumerable.Range(0, 20).ToArray();
                    object originalHiddenValue = grid.Table.Rows[100]["Value"];
                    for (long cycle = 1; cycle <= 40; cycle++)
                    {
                        grid.ApplyUpdates(DemoRows.Simulate(rows, visible, liveColumns, cycle));
                    }
                    Assert.AreEqual(originalHiddenValue, grid.Table.Rows[100]["Value"]);
                    for (int i = 0; i < rows.Count; i++)
                    {
                        Assert.AreEqual(rows[i].Alert, grid.Table.Rows[i]["Alert"], "报警状态必须与当前业务对象一致");
                    }
                    grid.SortBy(new[] { new SortDescriptor("Alert", false) });
                    bool seenHealthy = false;
                    for (int i = 0; i < grid.Table.DefaultView.Count; i++)
                    {
                        DataRowView view = grid.Table.DefaultView[i];
                        bool alarm = rows[(int)view["Id"] - 1].Alert;
                        if (!alarm) seenHealthy = true;
                        else Assert.IsFalse(seenHealthy, "报警行应排在全部非报警行之前");
                    }
                }
            });
        }
    }
}
