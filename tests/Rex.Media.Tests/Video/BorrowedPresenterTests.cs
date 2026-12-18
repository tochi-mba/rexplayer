using Rex.Media.Primitives;
using Rex.Media.TestKit;
using Rex.Media.Video;

namespace Rex.Media.Tests.Video;

public sealed class BorrowedPresenterTests
{
    private sealed class PlainPresenter : IVideoPresenter
    {
        public string Name => "plain";

        public void Present(VideoFrame frame)
        {
        }

        public void Dispose()
        {
        }
    }

    [Fact]
    public void APresenterWithoutAGraphicsDeviceOffersNone()
    {
        // A decoder asks the presenter for its device; one that draws without a card has none to lend.
        using IVideoPresenter presenter = new PlainPresenter();

        Assert.Null(presenter.Gpu);
    }

    [Fact]
    public void ABorrowedPresenterPassesPicturesThroughUntilItIsGivenBack()
    {
        using var owner = new RecordingVideoPresenter();
        using var frame = VideoFrame.Rent(PixelFormat.Bgra32, 2, 2);
        var borrowed = new BorrowedPresenter(owner);

        borrowed.Present(frame);
        borrowed.Dispose();
        borrowed.Present(frame);

        Assert.Equal(owner.Name, borrowed.Name);
        Assert.Equal(((IVideoPresenter)owner).Gpu, borrowed.Gpu);
        Assert.Single(owner.Shown);
        Assert.False(owner.Disposed);
        Assert.Throws<ArgumentNullException>(() => new BorrowedPresenter(null!));
    }
}
