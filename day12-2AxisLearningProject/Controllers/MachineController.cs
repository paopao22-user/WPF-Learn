using day12_2AxisLearningProject.Enums;
using day12_2AxisLearningProject.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace day12_2AxisLearningProject.Controllers
{
    /// <summary>
    /// 设备宏观业务状态机主控制器
    /// </summary>
    public class MachineController
    {
        // 持有受其调度的轴控制器与数据模型
        private readonly AxisController _xAxisController;
        private readonly AxisModel _xAxis;

        // 整机当前状态
        public MachineState State { get; private set; } = MachineState.Idle;

        // Running 状态里面的小步骤
        public int Step { get; private set; } = 0;

        // 用户是否按了启动
        private bool _startRequested;

        // 用户是否按了自动运行
        private bool _autoStartCommand;

        // 用户是否按了报警复位
        private bool _resetCommand; 

        private bool _homeStarted;

        //按钮请求方法
        public void Start()
        {
            _startRequested = true;
        }

        public void AutoStart()
        {
            _autoStartCommand = true;
        }

        public void Reset()
        {
            _resetCommand = true;
        }


        //构造函数注入
        public MachineController(AxisController axisController, AxisModel axisModel)
        {
            _xAxisController = axisController;

            _xAxis = axisModel;
        }

        /// <summary>
        /// 状态切换
        /// </summary>
        /// <returns></returns>
        public async Task RunStateMachineAsync()
        {
            while (true)
            {
                switch (State)
                {
                    case MachineState.Idle:
                        await HandleIdleAsync();
                        break;

                    case MachineState.Init:
                        await HandleInitAsync();
                        break;

                    case MachineState.Homing:
                        await HandleHomingAsync();
                        break;

                    case MachineState.Ready:
                        await HandleReadyAsync();
                        break;

                    case MachineState.Running:
                        await HandleRunningAsync();
                        break;

                    case MachineState.Completed:
                        await HandleCompletedAsync();
                        break;

                    case MachineState.Alarm:
                        await HandleAlarmAsync();
                        break;
                }
                // 扫描节拍延迟：模拟 PLC 扫描周期，释放 CPU 避免死锁满载
                await Task.Delay(100);
            }
        }

        /// <summary>
        /// 机器待机
        /// </summary>
        /// <returns></returns>
        private Task HandleIdleAsync()      // 1. 方法签名返回 Task，不加 async 关键字
        {
            Console.WriteLine("机器状态：Idle");

            // 3. 检查内存标志位：判断上位机界面是否下发了启动指令
            if (_startRequested)        //是否按了启动按钮
            {
                _startRequested = false;
                State = MachineState.Init;      // 将轴控状态机推进到下一个“初始化”状态
            }

            // 4. 关键所在：既然没有任何需要异步等待的操作，
            //    直接返回已经完成的任务实例，履行 Task 返回值的契约
            return Task.CompletedTask;
        }

        /// <summary>
        /// 检查设备能不能开始工作，并做初始化
        /// </summary>
        /// <returns></returns>
        private Task HandleInitAsync()
        {
            //检查报警
            if (_xAxis.Alarm)
            {
                State = MachineState.Alarm;
                Console.WriteLine("初始化失败：X轴报警");
                return Task.CompletedTask;
            }

            // 先开启伺服
            _xAxisController.ServoOn();
            State = MachineState.Homing;        //状态推进到 回零状态

            Console.WriteLine("Init → Homing");

            return Task.CompletedTask;
        }

        /// <summary>
        /// 回原点
        /// </summary>
        /// <returns></returns>
        private async Task HandleHomingAsync()
        {
            if (!_homeStarted)
            {
                _homeStarted = true;
                await _xAxisController.HomeAsync();
            }

            if (_xAxis.HomeDone)
            {
                _homeStarted = false;
                State = MachineState.Ready;
                Console.WriteLine("Homing → Ready");
            }
        }

        /// <summary>
        /// 机器准备好了：机器已经初始化 + 回零完成
        /// </summary>
        /// <returns></returns>
        private Task HandleReadyAsync()
        {
            if (_autoStartCommand)
            {
                _autoStartCommand = false;

                if (!CanStart())
                {
                    Console.WriteLine("启动条件不满足");
                    return Task.CompletedTask;
                }

                State = MachineState.Running;
            }

            return Task.CompletedTask;
        }

        /// <summary>
        /// 
        /// </summary>
        /// <returns></returns>
        private async Task HandleRunningAsync()
        {
            Console.WriteLine("机器状态: Running");

            try
            {
                switch (Step)
                {
                    case 0:
                        Console.WriteLine("Step 0：移动到 100");
                        await _xAxisController.MoveAbsoluteAsync(100);
                        Step = 10;
                        break;

                    case 10:
                        Console.WriteLine("Step 10: 移动到 200");
                        await _xAxisController.MoveAbsoluteAsync(200);
                        Step = 20;
                        break;

                    case 20:
                        Console.WriteLine("Step 20: 返回原点 0");
                        await _xAxisController.MoveAbsoluteAsync(0);
                        Step = 30;
                        break;

                    case 30:
                        Console.WriteLine("自动流程完成");

                        State = MachineState.Completed;
                        break;
                }
            }

            catch(Exception ex)
            {
                Console.WriteLine($"运动失败: {ex.Message}");

                State = MachineState.Alarm;
            }
        }


        private Task HandleCompletedAsync()
        {
            Console.WriteLine("机器状态：Completed，本次循环完成");

            Step = 0;
            State = MachineState.Ready;
            return Task.CompletedTask;
        }

        private Task HandleAlarmAsync()
        {
            Console.WriteLine("设备处于报警状态");

            if (_resetCommand)
            {
                _resetCommand = false;

                _xAxisController.ResetAlarm();

                if (!_xAxis.Alarm)
                {
                    State = MachineState.Init;

                    Console.WriteLine("Alarm → Init");
                }
            }


            return Task.CompletedTask;
        }


        private bool CanStart()
        {
            if (!_xAxis.ServoReady)
                return false;

            if (!_xAxis.HomeDone)
                return false;

            if (_xAxis.Alarm)
                return false;

            if (_xAxis.Busy)
                return false;

            return true;
        }


        
    }
}
