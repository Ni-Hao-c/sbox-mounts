using System.Threading;

/// <summary>
/// Generation-scoped mount session owning cooperative cancellation and active worker
/// accounting across background mount producers.
/// </summary>
internal sealed class Titanfall2MountSession : IDisposable
{
	readonly CancellationTokenSource _cancellation = new();
	readonly object _lifecycleLock = new();
	int _disposed;
	int _activeWorkers;

	internal int Generation { get; }
	internal CancellationToken Token => _cancellation.Token;
	internal bool IsActive => _disposed == 0 && !_cancellation.IsCancellationRequested;
	internal int ActiveWorkerCount => Interlocked.CompareExchange( ref _activeWorkers, 0, 0 );

	internal Titanfall2MountSession( int generation )
	{
		Generation = generation;
	}

	internal CancellationTokenSource CreateLinkedTokenSource( CancellationToken external )
	{
		lock ( _lifecycleLock )
		{
			if ( _disposed != 0 )
			{
				var cancelled = new CancellationTokenSource();
				cancelled.Cancel();
				return cancelled;
			}
			return CancellationTokenSource.CreateLinkedTokenSource( _cancellation.Token, external );
		}
	}

	internal Task RunWorker( Action<CancellationToken> work )
	{
		ArgumentNullException.ThrowIfNull( work );
		return RunWorker( token => { work( token ); return true; } );
	}

	internal Task<T> RunWorker<T>( Func<CancellationToken, T> work )
	{
		ArgumentNullException.ThrowIfNull( work );
		CancellationToken token;
		lock ( _lifecycleLock )
		{
			if ( _disposed != 0 || _cancellation.IsCancellationRequested )
				return Task.FromCanceled<T>( new CancellationToken( true ) );
			token = _cancellation.Token;
		}

		Interlocked.Increment( ref _activeWorkers );
		return Titanfall2Workers.Run( () =>
		{
			try
			{
				token.ThrowIfCancellationRequested();
				return work( token );
			}
			finally
			{
				Interlocked.Decrement( ref _activeWorkers );
			}
		} );
	}

	public void Dispose()
	{
		if ( Interlocked.Exchange( ref _disposed, 1 ) != 0 ) return;
		lock ( _lifecycleLock )
		{
			try { _cancellation.Cancel(); } catch ( ObjectDisposedException ) { }
			_cancellation.Dispose();
		}
	}
}
