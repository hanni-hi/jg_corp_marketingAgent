using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using MarketingAgent.Models;
using MarketingAgent.ViewModels;

namespace MarketingAgent;

/// <summary>
/// 메인 창을 초기화하고 화면 상태를 연결합니다.
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel(Clipboard.SetText, ConfirmManualPost);
    }

    private bool ConfirmManualPost(ActivityLog entry) =>
        MessageBox.Show(this,
            $"영상: {entry.VideoTitle}\n프로필: {entry.ProfileName}\n\n댓글:\n{entry.CommentText}\n\n"
            + "브라우저에서 위 댓글을 직접 게시하셨나요? 이 기록은 사용자 확인이며 YouTube API 검증은 포함하지 않습니다.",
            "사용자 게시 확인", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
        == MessageBoxResult.Yes;
}
