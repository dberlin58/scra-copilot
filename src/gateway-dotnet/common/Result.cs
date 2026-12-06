public enum ErrorType {Failure, Validation, NotFound, Conflict, Unauthorized, Forbidden, Unexpected}

public sealed record Error(String Code, ErrorType Type, string Title, string? Detail = null);

public sealed class Result<T> where T: notnull
{
    private readonly T? _value;
    private readonly Error? _error;
    private Result(T? value, Error? error) => (_value, _error) = (value, error);
    
    public static Result<T> Success(T value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new(value, null);
    }

    public static Result<T> Failure(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(default, error);
    }

    public TOut Match<TOut>(Func<T, TOut> onSuccess, Func<Error, TOut> onFailure) =>
        _error is null ? onSuccess(_value!) : onFailure(_error);
}

