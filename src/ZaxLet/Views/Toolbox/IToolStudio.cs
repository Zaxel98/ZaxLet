using System.Threading.Tasks;
using System.Windows;

namespace ZaxLet;

public interface IToolStudio
{
    FrameworkElement Element { get; }
    bool CloseTop();
    bool CanLeave();
    void Release();
    Task AddFiles(string[] paths);
    void SelectMode(string mode);
}
