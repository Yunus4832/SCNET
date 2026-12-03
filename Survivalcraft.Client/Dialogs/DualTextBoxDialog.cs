using System.Xml.Linq;

namespace Game.Dialogs;

/// <summary>
///     通用双输入框确认对话框。
/// </summary>
public sealed class DualTextBoxDialog : Dialog
{
    private readonly ButtonWidget _cancelButton;

    private readonly ButtonWidget _confirmButton;

    private readonly TextBoxWidget _firstTextBox;

    private readonly Func<string, string, bool> _handler;

    private readonly TextBoxWidget _secondTextBox;

    public DualTextBoxDialog(
        string title,
        string firstPlaceholder,
        string secondPlaceholder,
        string confirmButtonText,
        string firstText,
        string secondText,
        Func<string, string, bool> handler,
        int firstMaximumLength = 64,
        int secondMaximumLength = 2048
    )
    {
        ArgumentNullException.ThrowIfNull(handler);
        _handler = handler;
        LoadContents(this, AssetManager.Get<XElement>("Dialogs/DualTextBoxDialog"));

        Children.Find<LabelWidget>("DualTextBoxDialog.Title")!.Text = title;
        _firstTextBox = Children.Find<TextBoxWidget>("DualTextBoxDialog.First")!;
        _secondTextBox = Children.Find<TextBoxWidget>("DualTextBoxDialog.Second")!;
        _confirmButton = Children.Find<ButtonWidget>("DualTextBoxDialog.Confirm")!;
        _cancelButton = Children.Find<ButtonWidget>("DualTextBoxDialog.Cancel")!;

        _firstTextBox.MaximumLength = firstMaximumLength;
        _firstTextBox.PlaceholderText = firstPlaceholder;
        _firstTextBox.Text = firstText;
        _secondTextBox.MaximumLength = secondMaximumLength;
        _secondTextBox.PlaceholderText = secondPlaceholder;
        _secondTextBox.Text = secondText;
        _confirmButton.Text = confirmButtonText;
        _firstTextBox.HasFocus = true;
        _firstTextBox.Enter += delegate { _secondTextBox.HasFocus = true; };
        _secondTextBox.Enter += delegate { TryConfirm(); };
    }

    public override void Update()
    {
        if (_confirmButton.IsClicked)
        {
            TryConfirm();
        }
        else if (Input.Cancel || _cancelButton.IsClicked)
        {
            DialogsManager.HideDialog(this);
        }
    }

    private void TryConfirm()
    {
        if (_handler(_firstTextBox.Text, _secondTextBox.Text))
        {
            DialogsManager.HideDialog(this);
        }
    }
}
