using day12_2AxisLearningProject.Enums;
using day12_2AxisLearningProject.Models;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace day12_2AxisLearningProject.Controllers
{
    public class AxisController
    {
        private readonly AxisModel _axis;

        private CancellationTokenSource? _jogCts;  //用来通知 Jog 循环停止。

        public AxisController(AxisModel axis)
        {
            _axis = axis;
        }

        /// <summary>
        /// 伺服使能
        /// </summary>
        public void ServoOn()
        {
            if (_axis.Alarm)
            {
                Console.WriteLine("伺服存在报警，无法启动");
                return;
            }

            _axis.ServoReady = true;        //伺服状态为 true
            _axis.State = AxisState.Enabled;

            Console.WriteLine("伺服使能成功");
        }

        /// <summary>
        /// 回原点 Home
        /// </summary>
        /// <returns></returns>
        public async Task HomeAsync()
        {
            if (!_axis.ServoReady)
            {
                Console.WriteLine("伺服未使能");
                return;
            }

            if (_axis.Alarm)
            {
                Console.WriteLine("轴存在报警");
                return;
            }

            _axis.State = AxisState.Homing; //状态为回零中
            _axis.Busy = true;      //轴忙碌中
            _axis.HomeDone = false; //轴回零未完成

            Console.WriteLine("开始回原点");

            await Task.Delay(1500);

            _axis.CurrentPosition = 0;      //回零完成后，将当前位置寄存器清零，建立整机绝对机械坐标系原点（0.000mm）

            _axis.HomeDone = true;      //宣告基准建立完毕
            _axis.Busy = false;         // 解除忙碌锁定。
            _axis.State = AxisState.Ready;  //状态机进入就绪状态，允许开始自动生产

            Console.WriteLine("回原点完成，当前位置 = 0");
        }

        /// <summary>
        /// 实现绝对定位
        /// </summary>
        /// <param name="targetPosition"></param>
        /// <returns></returns>
        public async Task MoveAbsoluteAsync(double targetPosition)
        {
            // 1. 检查是否允许运动
            if (!CanMove())
                return;
            

            // 2. 检查软限位
            if(targetPosition < _axis.MinPosition || targetPosition > _axis.MaxPosition)
            {
                Console.WriteLine("目标位置超过软限位");
                return;
            }

            // 正负限位
            if(_axis.PositiveLimit && _axis.TargetPosition > _axis.CurrentPosition)
            {
                Console.WriteLine("正限位已触发，禁止继续正向运动");
                return;
            }

            if(_axis.NegativeLimit && _axis.TargetPosition < _axis.CurrentPosition)
            {
                Console.WriteLine("负限位已触发，禁止继续负向运动");
                return;
            }

            // 3. 设置运动状态
            _axis.TargetPosition = targetPosition;      //保存 TargetPosition
            _axis.Busy = true;                          //锁轴
            _axis.InPosition = false;                   //复位到位信号（向外部宣告：我正在走，还没到！)
            _axis.State = AxisState.Moving;             //切换运动状态

            Console.WriteLine($"开始运动：{_axis.CurrentPosition:F1} → {targetPosition:F1}");

            // 4. 模拟运动
            while(Math.Abs(_axis.CurrentPosition - targetPosition) > 0.1)
            {
                double direction = targetPosition > _axis.CurrentPosition ? 1 : -1;

                double step = 10 * direction;

                _axis.CurrentPosition += step;

                // 防止超过目标
                if (direction > 0 && _axis.CurrentPosition > targetPosition)
                {
                    _axis.CurrentPosition = targetPosition;
                }

                if (direction < 0 && _axis.CurrentPosition < targetPosition)
                {
                    _axis.CurrentPosition = targetPosition;
                }

                Console.WriteLine($"当前位置：{_axis.CurrentPosition:F1}");

                await Task.Delay(200);
            }


            // 5. 运动完成
            _axis.CurrentPosition = targetPosition;

            _axis.Busy = false;
            _axis.InPosition = true;
            _axis.State = AxisState.Ready;

            Console.WriteLine("定位完成！");
        }


        /// <summary>
        /// 实现相对定位
        /// </summary>
        /// <param name="distance"></param>
        /// <returns></returns>
        public async Task MoveRelativeAsync(double distance)
        {
            double targetPosition = _axis.CurrentPosition + distance;

            await MoveAbsoluteAsync(targetPosition);
        }

        /// <summary>
        /// 正向点动
        /// </summary>
        /// <returns></returns>
        public async Task JogPositiveAsync()        // 异步点动方法，避免阻塞 UI 线程
        {
            if (!_axis.ServoReady)
            {
                Console.WriteLine("伺服未使能");
                return;
            }

            if (_axis.Alarm)
            {
                Console.WriteLine("轴存在报警");
                return;
            }

            if (_axis.Busy)                       // 检查轴是否已被占用（正在定位或回零）
            {
                Console.WriteLine("轴正在运动");
                return;
            }

            //使用 CancellationTokenSource (取消令牌源) 是标准的异步打断机制。外部松开按钮时调用 _jogCts.Cancel()，当前循环就会感知并退出。
            _jogCts = new CancellationTokenSource();    //实例化取消令牌源，用于监听外部“松开按钮”信号

            _axis.Busy = true;                  //轴的状态改为忙碌，锁死其他动作
            _axis.State = AxisState.Jogging;    //状态机状态切入 Jogging(点动中)

            Console.WriteLine("开始 Jog+");

            try
            {
                while (!_jogCts.Token.IsCancellationRequested)
                {
                    // 正限位保护
                    if(_axis.CurrentPosition >= _axis.MaxPosition)
                    {
                        _axis.PositiveLimit = true;

                        Console.WriteLine("已到正限位！");
                        break;
                    }

                    _axis.CurrentPosition += 5;
                    Console.WriteLine($"当前的位置:{_axis.CurrentPosition:F1}");

                    await Task.Delay(100);
                }
            }

            finally
            {
                // 3. 停止后的状态收尾重置 (无论正常松手还是报错，必走这里)
                _axis.Busy = false;             // 解除忙碌锁
                _axis.State = AxisState.Ready;  // 恢复为就绪状态
                Console.WriteLine("Jog+ 停止");
            }
        }

        /// <summary>
        /// 停止点动
        /// </summary>
        public void StopJog()
        {
            if (_axis.State == AxisState.Jogging)             // 仅在点动状态下才响应停止
            {
                _jogCts?.Cancel();                            // 触发取消请求，通知 while 循环退出
                Console.WriteLine("发出点动停止请求 (StopJog)"); // 打印停止通知
            }
        }


        /// <summary>
        /// 负方向点动
        /// </summary>
        /// <returns></returns>
        public async Task JogNegativeAsync()
        {
            if (!_axis.ServoReady)
            {
                Console.WriteLine("伺服未使能");
                return;
            }

            if (_axis.Alarm)
            {
                Console.WriteLine("轴存在报警");
                return;
            }

            if (_axis.Busy)
            {
                Console.WriteLine("轴正在运动");
                return;
            }

            _jogCts = new CancellationTokenSource();

            _axis.Busy = true;
            _axis.State = AxisState.Jogging;

            Console.WriteLine("开始 Jog-");

            try
            {
                while (!_jogCts.Token.IsCancellationRequested)
                {
                    //负限位保护
                    if(_axis.CurrentPosition <= _axis.MinPosition)
                    {
                        _axis.NegativeLimit = true;
                        Console.WriteLine("已到达负限位");
                        break;
                    }

                    _axis.CurrentPosition -= 5;

                    Console.WriteLine($"当前位置:{_axis.CurrentPosition:F1}");
                    await Task.Delay(100);
                }
            }

            finally
            {
                _axis.Busy = false;
                _axis.State = AxisState.Ready;
                Console.WriteLine("Jog- 停止");
            }
        }

        /// <summary>
        /// 模拟伺服报警
        /// </summary>
        public void TriggerAlarm()
        {
            _axis.Alarm = true;

            _axis.Busy = false;
            _axis.InPosition = false;

            _axis.State = AxisState.Alarm;

            StopJog();

            Console.WriteLine("伺服报警");
        }

        /// <summary>
        /// 报警复位
        /// </summary>
        public void ResetAlarm()
        {
            if (!_axis.Alarm)
            {
                Console.WriteLine("当前没有报警");
                return;
            }

            _axis.Alarm = false;

            _axis.State = _axis.HomeDone ? AxisState.Ready : AxisState.Enabled;
            Console.WriteLine("报警已复位");
        }

        /// <summary>
        /// 能否移动
        /// </summary>
        /// <returns></returns>
        private bool CanMove()
        {
            if (!_axis.ServoReady)
            {
                Console.WriteLine("伺服未使能");
                return false;
            }

            if (_axis.Alarm)
            {
                Console.WriteLine("轴存在报警");
                return false;
            }

            if (!_axis.HomeDone)
            {
                Console.WriteLine("伺服未回原点");
                return false;
            }

            if (_axis.Busy)
            {
                    Console.WriteLine("轴正在运动");
                    return false;
            }

            return true;
        }
    }
}
