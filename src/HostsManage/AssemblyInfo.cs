using PropertyChanged;

// 只让 Fody 织入领域模型中的 INotifyPropertyChanged。
// ViewModel 使用 CommunityToolkit.Mvvm 的 ObservableObject / 源生成器，
// 通过过滤器避免同一属性收到两次变更通知。
[assembly: FilterType(@"^HostsManage\.Models\.")]
