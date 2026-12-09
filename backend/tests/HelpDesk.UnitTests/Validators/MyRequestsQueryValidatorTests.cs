using HelpDesk.Api.Dtos;
using HelpDesk.Api.Validators;
using Xunit;

namespace HelpDesk.UnitTests.Validators;

public class MyRequestsQueryValidatorTests
{
    private readonly MyRequestsQueryValidator sut = new();

    [Theory]
    [InlineData(1, 10, true)]
    [InlineData(3, 25, true)]
    [InlineData(1, 50, true)]
    [InlineData(0, 10, false)]
    [InlineData(1, 7, false)]
    [InlineData(1, 100, false)]
    public void Page_and_page_size_follow_the_allowed_values(int page, int pageSize, bool valid)
    {
        var result = sut.Validate(new MyRequestsQuery { Page = page, PageSize = pageSize });

        Assert.Equal(valid, result.IsValid);
    }
}
