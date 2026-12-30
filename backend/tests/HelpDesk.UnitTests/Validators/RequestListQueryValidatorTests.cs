using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Validators;
using Xunit;

namespace HelpDesk.UnitTests.Validators;

public class RequestListQueryValidatorTests
{
    private readonly RequestListQueryValidator sut = new();

    [Theory]
    [InlineData(1, 10, true)]
    [InlineData(3, 25, true)]
    [InlineData(1, 50, true)]
    [InlineData(0, 10, false)]
    [InlineData(1, 7, false)]
    [InlineData(1, 100, false)]
    public void Page_and_page_size_follow_the_allowed_values(int page, int pageSize, bool valid)
    {
        var result = sut.Validate(new RequestListQuery { Page = page, PageSize = pageSize });

        Assert.Equal(valid, result.IsValid);
    }

    [Fact]
    public void An_unknown_status_priority_or_sort_is_refused()
    {
        var result = sut.Validate(new RequestListQuery
        {
            Status = (RequestStatus)9,
            Priority = (Priority)9,
            Sort = (RequestSortField)9,
        });

        Assert.Equal(3, result.Errors.Count);
    }

    [Fact]
    public void Known_filters_are_accepted()
    {
        var result = sut.Validate(new RequestListQuery
        {
            Status = RequestStatus.InProgress,
            Priority = Priority.High,
            SubCategoryId = 3,
            Search = "dock",
            CreatedFrom = new DateOnly(2026, 12, 1),
            CreatedTo = new DateOnly(2026, 12, 1),
        });

        Assert.True(result.IsValid);
    }

    [Fact]
    public void An_end_date_before_the_start_date_is_refused()
    {
        var result = sut.Validate(new RequestListQuery { CreatedFrom = new DateOnly(2026, 12, 5), CreatedTo = new DateOnly(2026, 12, 4) });

        Assert.False(result.IsValid);
    }

    [Fact]
    public void The_my_requests_query_follows_the_shared_rules()
    {
        var mine = new MyRequestsQueryValidator();

        Assert.True(mine.Validate(new MyRequestsQuery { Open = true, NeedsReply = true, PageSize = 25 }).IsValid);
        Assert.False(mine.Validate(new MyRequestsQuery { PageSize = 7 }).IsValid);
        Assert.False(mine.Validate(new MyRequestsQuery { CreatedFrom = new DateOnly(2026, 12, 10), CreatedTo = new DateOnly(2026, 12, 1) }).IsValid);
    }

    [Fact]
    public void The_assigned_requests_query_follows_the_shared_rules_and_checks_the_view()
    {
        var assigned = new AssignedRequestsQueryValidator();

        Assert.True(assigned.Validate(new AssignedRequestsQuery { View = AssignedQuickView.RequesterReplied, PageSize = 25 }).IsValid);
        Assert.False(assigned.Validate(new AssignedRequestsQuery { View = (AssignedQuickView)9 }).IsValid);
        Assert.False(assigned.Validate(new AssignedRequestsQuery { PageSize = 7 }).IsValid);
    }

    [Fact]
    public void Search_text_longer_than_100_characters_is_refused()
    {
        var result = sut.Validate(new RequestListQuery { Search = new string('a', 101) });

        Assert.False(result.IsValid);
    }
}
