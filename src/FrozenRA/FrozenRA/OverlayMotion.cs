using System;

namespace FrozenRA;

public sealed class OverlayMotion
{
	private double _from;

	private double _to;

	private double _started;

	private double _duration;

	private bool _initialized;

	public void Snap(double value, double now)
	{
		_from = (_to = value);
		_started = now;
		_duration = 0.0;
		_initialized = true;
	}

	public double Sample(double now)
	{
		if (_duration <= 0.0)
		{
			return _to;
		}
		double num = Math.Clamp((now - _started) / _duration, 0.0, 1.0);
		if (!(num >= 1.0))
		{
			return _from + (_to - _from) * (1.0 - Math.Pow(1.0 - num, 3.0));
		}
		return _to;
	}

	public double MoveTo(double target, double now, double duration)
	{
		if (!_initialized)
		{
			Snap(target, now);
		}
		if (target != _to)
		{
			_from = Sample(now);
			_to = target;
			_started = now;
			_duration = Math.Max(0.0, duration);
		}
		return Sample(now);
	}
}
