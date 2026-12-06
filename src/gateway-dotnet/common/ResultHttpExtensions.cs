public static class ResultHttpExtensions
{
    public static IResult ToProblem(this Error error) => Results.Problem(
        statusCode: error.Type switch
        {
            ErrorType.Failure => StatusCodes.Status400BadRequest,
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            ErrorType.Unexpected => StatusCodes.Status500InternalServerError,
            _ => throw new ArgumentOutOfRangeException(nameof(error))
        },
        title: error.Title,
        detail: error.Detail,
        extensions: new Dictionary<string, object?> { ["code"] = error.Code}
    );

    public static IResult ToHttp<T>(this Result<T> result, Func<T, IResult> onSuccess) 
    where T: notnull =>
        result.Match(onSuccess, error => error.ToProblem());
}