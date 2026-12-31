namespace FrozenRA;

internal static class FrameBuffers
{
	private static readonly object Gate = new object();

	private static byte[] _first;

	private static byte[] _second;

	private static int _length;

	public static byte[] Rent(int length)
	{
		lock (Gate)
		{
			if (_length != length)
			{
				_first = (_second = null);
				_length = length;
			}
			if (_first != null)
			{
				byte[] first = _first;
				_first = _second;
				_second = null;
				return first;
			}
		}
		return new byte[length];
	}

	public static void Return(byte[] buffer)
	{
		if (buffer == null)
		{
			return;
		}
		lock (Gate)
		{
			if (buffer.Length == _length)
			{
				if (_first == null)
				{
					_first = buffer;
				}
				else if (_second == null)
				{
					_second = buffer;
				}
			}
		}
	}

	public static void Clear()
	{
		lock (Gate)
		{
			_first = (_second = null);
			_length = 0;
		}
	}
}
