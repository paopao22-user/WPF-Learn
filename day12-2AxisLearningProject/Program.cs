
using day12_2AxisLearningProject.Controllers;
using day12_2AxisLearningProject.Models;



AxisModel axis = new AxisModel();

AxisController controller = new AxisController(axis);

// ======================
// 1. 使能
// ======================
controller.ServoOn();

// ======================
// 2. 回零
// ======================
await controller.HomeAsync();

// ======================
// 3. 绝对定位
// ======================
await controller.MoveAbsoluteAsync(100);

// ======================
// 4. 相对定位
// ======================
await controller.MoveRelativeAsync(50);

// 当前应该150
Console.WriteLine($"当前位置为: {axis.CurrentPosition:F1}");

// ======================
// 5. 模拟报警
// ======================
controller.TriggerAlarm();

// 报警状态下尝试运动
await controller.MoveAbsoluteAsync(50);

// ======================
// 6. 报警复位
// ======================
controller.ResetAlarm();

// ======================
// 7. 再运动
// ======================
await controller.MoveAbsoluteAsync(100);


// ======================
// 8. 测试点动Jog
// ======================
Task jogTask =  controller.JogPositiveAsync();
await Task.Delay(1000);
controller.StopJog();
await jogTask;
