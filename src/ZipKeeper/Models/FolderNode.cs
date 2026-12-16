using System.Collections.ObjectModel;
using ZipKeeper.Helpers;

namespace ZipKeeper.Models
{
    public sealed class FolderNode : ObservableObject
    {
        private bool _isExpanded;
        private bool _isSelected;

        public string Name { get; set; } = "";
        public string IconKey { get; set; } = "tree_plain";
        public string? Path { get; set; }
        public string Kind { get; set; } = "folder";
        public ObservableCollection<FolderNode> Children { get; set; } = new ObservableCollection<FolderNode>();

        public bool IsExpanded
        {
            get => _isExpanded;
            set => SetField(ref _isExpanded, value);
        }

        public bool IsSelected
        {
            get => _isSelected;
            set => SetField(ref _isSelected, value);
        }
    }
}
