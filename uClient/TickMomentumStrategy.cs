using System;
using System.Collections.Generic;
using System.Diagnostics;

public class TickMomentumStrategy
{
    private readonly object _syncRoot = new object();
    private readonly Queue<TickData> _ticks =
        new Queue<TickData>();

    public int WindowMs { get; set; } = 1000;
    public int MinTickCount { get; set; } = 5;

    public double MinJump { get; set; } = 0.10;
    public double MinDirectionRatio { get; set; } = 0.70;
    public double MinNetChange { get; set; } = 0.80;
    public double MinMomentumRatio { get; set; } = 0.60;

    public double MaxSpread { get; set; } = 0.30;

    /// <summary>原子更新事件参数，并清空旧配置下的Tick窗口。</summary>
    public void Configure(int windowMs, double minJump, int minTickCount,
                          double minDirectionRatio)
    {
        if (windowMs <= 0 || minTickCount <= 0 || minTickCount == int.MaxValue ||
            double.IsNaN(minJump) || double.IsInfinity(minJump) || minJump <= 0 ||
            double.IsNaN(minDirectionRatio) || minDirectionRatio <= 0.5 || minDirectionRatio > 1)
            throw new ArgumentOutOfRangeException("Invalid event momentum configuration");
        lock (_syncRoot)
        {
            WindowMs = windowMs;
            MinJump = minJump;
            MinTickCount = minTickCount;
            MinDirectionRatio = minDirectionRatio;
            _ticks.Clear();
        }
    }

    private class TickData
    {
        public long Timestamp;
        public double Price;
    }

    public class MomentumResult
    {
        public int UpCount;
        public int DownCount;

        public double UpRatio;
        public double DownRatio;

        public double UpMove;
        public double DownMove;

        public double NetChange;
        public double MomentumRatio;

        public double Change500Ms;
        public double Change200Ms;

        // 0 = WAIT, 1 = BUY, 2 = SELL
        public int Signal;
    }

    private static double ElapsedMs(long start, long end)
    {
        return (end - start) * 1000.0
               / Stopwatch.Frequency;
    }

    public MomentumResult OnTick(double bid, double ask)
    {
        lock (_syncRoot)
        {
            var result = new MomentumResult();

            if (bid <= 0 || ask < bid ||
                double.IsNaN(bid) || double.IsNaN(ask) ||
                double.IsInfinity(bid) ||
                double.IsInfinity(ask))
            {
                return result;
            }

            long now = Stopwatch.GetTimestamp();

            // 使用中间价减少单边点差变化干扰
            double price = (bid + ask) / 2.0;

            _ticks.Enqueue(new TickData
            {
                Timestamp = now,
                Price = price
            });

            // 移除窗口之外的Tick
            while (_ticks.Count > 0 &&
                   ElapsedMs(
                       _ticks.Peek().Timestamp, now
                   ) > WindowMs)
            {
                _ticks.Dequeue();
            }

            TickData[] ticks = _ticks.ToArray();

            if (ticks.Length < MinTickCount + 1)
                return result;

            for (int i = 1; i < ticks.Length; i++)
            {
                double diff =
                    ticks[i].Price - ticks[i - 1].Price;

                // 方向次数过滤微小跳动
                if (diff >= MinJump - 1e-9)
                    result.UpCount++;
                else if (diff <= -MinJump + 1e-9)
                    result.DownCount++;

                // 所有价格变化参与动量计算
                if (diff > 0)
                    result.UpMove += diff;
                else if (diff < 0)
                    result.DownMove += -diff;
            }

            int count =
                result.UpCount + result.DownCount;

            if (count == 0)
                return result;

            result.UpRatio =
                (double)result.UpCount / count;

            result.DownRatio =
                (double)result.DownCount / count;

            result.NetChange =
                ticks[ticks.Length - 1].Price -
                ticks[0].Price;

            double totalMove =
                result.UpMove + result.DownMove;

            if (totalMove > 0)
            {
                result.MomentumRatio =
                    result.NetChange / totalMove;
            }

            result.Change500Ms =
                GetWindowChange(ticks, now, 500);

            result.Change200Ms =
                GetWindowChange(ticks, now, 200);

            // 基础过滤
            if (count < MinTickCount ||
                ask - bid > MaxSpread)
            {
                return result;
            }

            // BUY信号
            if (result.UpRatio >= MinDirectionRatio &&
                result.NetChange >= MinNetChange &&
                result.MomentumRatio >= MinMomentumRatio &&
                result.Change500Ms > 0 &&
                result.Change200Ms > 0)
            {
                result.Signal = 1;
            }
            // SELL信号
            else if (
                result.DownRatio >= MinDirectionRatio &&
                result.NetChange <= -MinNetChange &&
                result.MomentumRatio <= -MinMomentumRatio &&
                result.Change500Ms < 0 &&
                result.Change200Ms < 0)
            {
                result.Signal = 2;
            }

            return result;
        }
    }

    private static double GetWindowChange(
        TickData[] ticks,
        long now,
        int windowMs)
    {
        for (int i = 0; i < ticks.Length; i++)
        {
            if (ElapsedMs(ticks[i].Timestamp, now)
                <= windowMs)
            {
                return ticks[ticks.Length - 1].Price
                       - ticks[i].Price;
            }
        }

        return 0;
    }

    public void Reset()
    {
        lock (_syncRoot)
        {
            _ticks.Clear();
        }
    }
}