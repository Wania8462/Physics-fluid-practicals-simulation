using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>The UI of one window field</summary>
public class FieldUI : MonoBehaviour
{
    private const float SeparatorMargin = 16, SeparatorThickness = 2;
    private const int SliderHeight = 20, PlotHeight = 152;
    /// <summary>How tall a row is for the text in it: main text or a control, and captions</summary>
    private const float RowPerText = 1.45f, CaptionRowPerText = 1.3f;
    /// <summary>A unit's text size as a part of the label's, and the least it shrinks to as a part of that</summary>
    private const float UnitTextScale = 0.8f, SmallestUnitFit = 0.5f;
    /// <summary>A text field's size as a part of the main text's</summary>
    private const float TextFieldScale = 0.9f;
    /// <summary>How far left of its place in the prefab the unit sits, to keep it off the window's edge</summary>
    private const float UnitNudge = 5;

    /// <summary>Space above, below and between a field's rows, in pixels</summary>
    private static int Pad => Mathf.RoundToInt(UITheme.Current.spacing);
    /// <summary>Height of a row of main text or of a control, in pixels</summary>
    private static int Row => Mathf.RoundToInt(RowPerText * UITheme.Current.sizeMain);
    /// <summary>Height of a row of captions, in pixels</summary>
    private static int CaptionRow => Mathf.RoundToInt(CaptionRowPerText * UITheme.Current.sizeCaption);
    /// <summary>Room above the plot for the field's name and below it for the time axis, in pixels</summary>
    private static int GraphTop => Pad + Row;
    private static int GraphBottom => CaptionRow + Pad;

    /// <summary>Height of a field's UI in pixels, which follows the theme's text sizes and spacing</summary>
    public static int HeightOf(FieldType type)
    {
        return type switch
        {
            FieldType.Numeric => 3 * Pad + Row + SliderHeight + CaptionRow,
            FieldType.Dropdown => 2 * Row + 2 * Pad + Pad / 2,
            FieldType.Separator => 2 * Pad,
            FieldType.Graph => GraphTop + PlotHeight + GraphBottom,
            FieldType.Text => Row + 3 * Pad,
            _ => Row + 2 * Pad,
        };
    }

    [SerializeField] private TMP_Text label;
    [SerializeField] private TMP_Text unit;
    [SerializeField] private TMP_Text minText;
    [SerializeField] private TMP_Text maxText;
    [SerializeField] private TMP_InputField input;
    [SerializeField] private Slider slider;
    [SerializeField] private TMP_Dropdown dropdown;
    [SerializeField] private Toggle toggle;

    private Field field;
    private int index;
    private Image separator;
    private Button foldoutButton;
    private LineGraph graph;
    private TMP_Text graphHigh, graphLow, graphOldest, graphNewest;
    private GameObject buttonRow;
    private TMP_Text[] buttonTexts;

    /// <summary>Seconds a message about what was typed stays in the input box</summary>
    internal const float ErrorSeconds = 2;
    internal const string NotANumberMessage = "Please enter a number", TooBigMessage = "Too big", TooSmallMessage = "Too small";

    private TMP_Text errorText;
    private Coroutine errorTimer;
    /// <summary>The message showing in the input box, null when there's none</summary>
    internal string ErrorMessage { get; private set; }

    /// <summary>Raised with the field's index and new value when the user edits it</summary>
    public event Action<int, Field> Changed;

    private void Awake()
    {
        slider.onValueChanged.AddListener(SetValue);
        input.onEndEdit.AddListener(OnInputEntered);
        input.onSelect.AddListener(_ => HideError());
        dropdown.onValueChanged.AddListener(OnDropdownChanged);
        toggle.onValueChanged.AddListener(OnToggleChanged);

        // The styler sizes its sprites from the laid-out controls
        Layout();
        UIStyler.Apply(transform);
    }

    /// <summary>Stacks the controls in rows whose heights follow the theme. Where they sit across the field stays as in the prefab</summary>
    private void Layout()
    {
        int secondRow = Pad + Row + Pad;
        int captions = secondRow + SliderHeight + Pad / 2;

        Place(label.rectTransform, Pad, Row);
        Place((RectTransform)input.transform, Pad, Row);
        Place(unit.rectTransform, Pad, Row);
        unit.rectTransform.anchoredPosition -= new Vector2(UnitNudge, 0);
        Place((RectTransform)slider.transform, secondRow, SliderHeight);
        Place(minText.rectTransform, captions, CaptionRow);
        Place(maxText.rectTransform, captions, CaptionRow);
        Place((RectTransform)dropdown.transform, Pad + Row + Pad / 2, Row);

        // The toggle stays square with its right edge where it was
        RectTransform box = (RectTransform)toggle.transform;
        float right = box.anchoredPosition.x + box.sizeDelta.x;
        box.sizeDelta = new Vector2(Row, Row);
        box.anchoredPosition = new Vector2(right - Row, -Pad);
    }

    /// <param name="top">How far below the field's top edge, in pixels</param>
    private static void Place(RectTransform rect, float top, float height)
    {
        rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, -top);
        rect.sizeDelta = new Vector2(rect.sizeDelta.x, height);
    }

    /// <summary>Gives the field's texts and lines the theme's sizes and colours. Its controls are styled by UIStyler</summary>
    public void ApplyTheme()
    {
        foreach (TMP_Text text in GetComponentsInChildren<TMP_Text>(true))
            text.fontSize = UITheme.Current.sizeMain;
        SizeText();

        foreach (TMP_Text caption in new[] { minText, maxText, graphHigh, graphLow, graphOldest, graphNewest })
        {
            if (caption)
                MakeCaption(caption);
        }

        if (separator)
            separator.color = UITheme.Colors.border;
        if (graph)
            graph.frameColor = UITheme.Colors.border;
        SizeUnit();
    }

    /// <summary>
    /// The unit beside a text box is a bit smaller than the label. A readout's value is as large as its name.
    /// Either shrinks further when it wouldn't fit on one line
    /// </summary>
    private void SizeUnit()
    {
        float size = UITheme.Current.sizeMain * (field.fieldType == FieldType.Readout ? 1 : UnitTextScale);
        unit.textWrappingMode = TextWrappingModes.NoWrap;
        unit.enableAutoSizing = true;
        unit.fontSizeMax = size;
        unit.fontSizeMin = size * SmallestUnitFit;
    }

    /// <summary>A text field's line is smaller than other labels</summary>
    private void SizeText()
    {
        if (field.fieldType == FieldType.Text)
            label.fontSize = UITheme.Current.sizeMain * TextFieldScale;
    }

    private static void MakeCaption(TMP_Text text)
    {
        text.fontSize = UITheme.Current.sizeCaption;
        text.color = UITheme.Colors.textSecondary;
    }

    /// <summary>Shows a field. index is its position in the window</summary>
    public void Bind(Field field, int index)
    {
        this.field = field;
        this.index = index;
        SizeUnit();
        label.text = LabelText();

        bool isSeparator = field.fieldType == FieldType.Separator;
        if (isSeparator && separator == null)
            separator = CreateSeparator();
        if (separator != null)
            separator.gameObject.SetActive(isSeparator);

        bool isFoldout = field.fieldType == FieldType.Foldout;
        if (isFoldout && foldoutButton == null)
            foldoutButton = CreateFoldoutButton();
        if (foldoutButton != null)
            foldoutButton.gameObject.SetActive(isFoldout);

        bool isGraph = field.fieldType == FieldType.Graph;
        if (isGraph && graph == null)
            CreateGraph();
        if (graph != null)
            graph.gameObject.SetActive(isGraph);
        if (isGraph)
            ShowGraph();

        bool isButtons = field.fieldType == FieldType.Buttons;
        if (isButtons && buttonRow == null)
            CreateButtons();
        if (buttonRow != null)
            buttonRow.SetActive(isButtons);
        if (isButtons)
        {
            for (int i = 0; i < buttonTexts.Length; i++)
                buttonTexts[i].text = field.options[i];
        }

        // A text line sits a pad lower, so it doesn't crowd the title bar, and in the middle of the row
        bool isText = field.fieldType == FieldType.Text;
        if (isText)
        {
            Place(label.rectTransform, 2 * Pad, Row);
            label.horizontalAlignment = HorizontalAlignmentOptions.Center;
            SizeText();
        }

        // Nothing sits beside a foldout's, graph's or text's label, so it can use the whole row
        if (isFoldout || isGraph || isText)
        {
            RectTransform labelRect = label.rectTransform;
            labelRect.sizeDelta = new Vector2(((RectTransform)transform).sizeDelta.x - 2 * labelRect.anchoredPosition.x, labelRect.sizeDelta.y);
        }

        bool numeric = field.fieldType == FieldType.Numeric;
        bool readout = field.fieldType == FieldType.Readout;
        input.gameObject.SetActive(numeric);
        unit.gameObject.SetActive(numeric || readout);
        slider.gameObject.SetActive(numeric);
        minText.gameObject.SetActive(numeric);
        maxText.gameObject.SetActive(numeric);
        dropdown.gameObject.SetActive(field.fieldType == FieldType.Dropdown);
        toggle.gameObject.SetActive(field.fieldType == FieldType.Toggle);

        if (readout)
        {
            ShowReadout();
        }
        else if (numeric)
        {
            unit.text = field.unit;
            minText.text = field.min.ToString();
            maxText.text = field.max.ToString();
            slider.minValue = field.min;
            slider.maxValue = field.max;
            ShowValue(field.value);
        }
        else if (field.fieldType == FieldType.Dropdown)
        {
            dropdown.ClearOptions();
            dropdown.AddOptions(new List<string>(field.options));
            dropdown.SetValueWithoutNotify(field.selected);
        }
        else if (field.fieldType == FieldType.Toggle)
        {
            toggle.SetIsOnWithoutNotify(field.isOn);
        }
    }

    /// <summary>A thin line across the middle of the separator</summary>
    private Image CreateSeparator()
    {
        Image line = new GameObject("Separator", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        line.raycastTarget = false;
        line.color = UITheme.Colors.border;

        RectTransform rect = line.rectTransform;
        rect.SetParent(transform, false);
        rect.anchorMin = new Vector2(0, 1);
        rect.anchorMax = new Vector2(1, 1);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(-2 * SeparatorMargin, SeparatorThickness);
        rect.anchoredPosition = new Vector2(0, -HeightOf(FieldType.Separator) / 2f);
        return line;
    }

    /// <summary>One button per option, sharing a row equally</summary>
    private void CreateButtons()
    {
        const float Gap = 8;

        RectTransform row = new GameObject("Buttons", typeof(RectTransform)).GetComponent<RectTransform>();
        row.SetParent(transform, false);
        row.anchorMin = new Vector2(0, 1);
        row.anchorMax = new Vector2(1, 1);
        row.pivot = new Vector2(0.5f, 1);
        row.sizeDelta = new Vector2(-2 * SeparatorMargin, Row);
        row.anchoredPosition = new Vector2(0, -Pad);
        buttonRow = row.gameObject;

        int count = field.options.Length;
        buttonTexts = new TMP_Text[count];

        for (int i = 0; i < count; i++)
        {
            Button button = new GameObject("Button", typeof(RectTransform), typeof(Image), typeof(Button)).GetComponent<Button>();

            RectTransform rect = (RectTransform)button.transform;
            rect.SetParent(row, false);
            rect.anchorMin = new Vector2((float)i / count, 0);
            rect.anchorMax = new Vector2((float)(i + 1) / count, 1);
            rect.offsetMin = new Vector2(Gap / 2, 0);
            rect.offsetMax = new Vector2(-Gap / 2, 0);

            TMP_Text text = Instantiate(label, rect);
            text.horizontalAlignment = HorizontalAlignmentOptions.Center;
            text.verticalAlignment = VerticalAlignmentOptions.Middle;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false;
            text.rectTransform.anchorMin = Vector2.zero;
            text.rectTransform.anchorMax = Vector2.one;
            text.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            text.rectTransform.offsetMin = Vector2.zero;
            text.rectTransform.offsetMax = Vector2.zero;
            buttonTexts[i] = text;

            int pressed = i;
            button.onClick.AddListener(() =>
            {
                field.selected = pressed;
                Changed?.Invoke(index, field);

                // A selected button would also be pressed by Space, the pause key
                EventSystem.current.SetSelectedGameObject(null);
            });
        }

        UIStyler.Apply(row);
    }

    /// <summary>The plot and its axis labels</summary>
    private void CreateGraph()
    {
        graph = new GameObject("Graph", typeof(RectTransform), typeof(LineGraph)).GetComponent<LineGraph>();
        graph.raycastTarget = false;
        graph.frameColor = UITheme.Colors.border;

        RectTransform rect = graph.rectTransform;
        rect.SetParent(transform, false);
        rect.anchorMin = new Vector2(0, 1);
        rect.anchorMax = new Vector2(1, 1);
        rect.pivot = new Vector2(0.5f, 1);
        rect.sizeDelta = new Vector2(-2 * SeparatorMargin, PlotHeight);
        rect.anchoredPosition = new Vector2(0, -GraphTop);

        const float Inset = 4, Gap = 2;
        graphHigh = CreateGraphLabel(new Vector2(0, 1), new Vector2(Inset, -Gap));
        graphLow = CreateGraphLabel(new Vector2(0, 0), new Vector2(Inset, Gap));
        graphOldest = CreateGraphLabel(new Vector2(0, 0), new Vector2(0, -CaptionRow - Gap));
        graphNewest = CreateGraphLabel(new Vector2(1, 0), new Vector2(0, -CaptionRow - Gap));
        graphNewest.text = "now";
    }

    /// <summary>A small text at a corner of the plot, aligned towards that corner's side</summary>
    private TMP_Text CreateGraphLabel(Vector2 corner, Vector2 offset)
    {
        TMP_Text text = Instantiate(label, graph.transform);
        MakeCaption(text);
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.horizontalAlignment = corner.x == 0 ? HorizontalAlignmentOptions.Left : HorizontalAlignmentOptions.Right;
        text.raycastTarget = false;

        RectTransform rect = text.rectTransform;
        rect.anchorMin = corner;
        rect.anchorMax = corner;
        rect.pivot = corner;
        rect.sizeDelta = new Vector2(150, CaptionRow);
        rect.anchoredPosition = offset;
        return text;
    }

    /// <summary>Fits the vertical axis to every line being shown and draws them</summary>
    private void ShowGraph()
    {
        Vector2[][] lines = field.graphLines ?? Array.Empty<Vector2[]>();
        float lowest = float.PositiveInfinity, highest = float.NegativeInfinity;

        foreach (Vector2[] line in lines)
        {
            foreach (Vector2 point in line)
            {
                lowest = Mathf.Min(lowest, point.y);
                highest = Mathf.Max(highest, point.y);
            }
        }

        if (lowest > highest)
            lowest = highest = 0;

        // A little space so the line doesn't touch the frame
        float middle = (lowest + highest) / 2;
        float halfRange = 0.55f * Mathf.Max(highest - lowest, field.graphMinRange);
        float low = middle - halfRange, high = middle + halfRange;

        graph.Show(lines, field.graphSeconds, low, high);
        graphHigh.text = $"{high:0.#} {field.unit}";
        graphLow.text = $"{low:0.#} {field.unit}";
        graphOldest.text = $"-{field.graphSeconds:0} s";
    }

    /// <summary>Writes the value and unit as one plain text against the right edge, as large as the name</summary>
    private void ShowReadout()
    {
        RectTransform labelRect = label.rectTransform;
        RectTransform unitRect = unit.rectTransform;
        float margin = labelRect.anchoredPosition.x;

        label.textWrappingMode = TextWrappingModes.NoWrap;
        float labelWidth = label.GetPreferredValues().x;
        labelRect.sizeDelta = new Vector2(labelWidth, labelRect.sizeDelta.y);

        float left = margin + labelWidth + margin;
        unit.textWrappingMode = TextWrappingModes.NoWrap;
        unit.horizontalAlignment = HorizontalAlignmentOptions.Right;
        unitRect.anchoredPosition = new Vector2(left, unitRect.anchoredPosition.y);
        unitRect.sizeDelta = new Vector2(((RectTransform)transform).sizeDelta.x - left - margin, unitRect.sizeDelta.y);

        string gap = field.unit == "%" ? "" : " ";
        unit.text = $"{field.value.ToString(field.format ?? "0.#")}{gap}{field.unit}";
    }

    /// <summary>The field's name, with an arrow showing whether a foldout is open</summary>
    private string LabelText()
    {
        if (field.fieldType == FieldType.Foldout)
            return (field.isOn ? "▼ " : "► ") + field.name;

        return field.name ?? "";
    }

    /// <summary>An invisible button covering the whole row</summary>
    private Button CreateFoldoutButton()
    {
        Button button = new GameObject("Foldout", typeof(RectTransform), typeof(Image), typeof(Button)).GetComponent<Button>();
        button.transition = Selectable.Transition.None;
        button.onClick.AddListener(OnFoldoutClicked);

        Image hitArea = button.GetComponent<Image>();
        hitArea.color = Color.clear;

        RectTransform rect = hitArea.rectTransform;
        rect.SetParent(transform, false);
        rect.anchorMin = new Vector2(0, 1);
        rect.anchorMax = new Vector2(1, 1);
        rect.pivot = new Vector2(0.5f, 1);
        rect.sizeDelta = new Vector2(0, field.GetHeight());
        rect.anchoredPosition = Vector2.zero;
        return button;
    }

    private void OnFoldoutClicked()
    {
        field.isOn = !field.isOn;
        label.text = LabelText();
        Changed?.Invoke(index, field);
    }

    private void OnInputEntered(string text)
    {
        if (!float.TryParse(text, out float value) || float.IsNaN(value))
        {
            ShowValue(field.value);
            ShowError(NotANumberMessage);
            return;
        }

        if (value > field.max)
            ShowError(TooBigMessage);
        else if (value < field.min)
            ShowError(TooSmallMessage);
        SetValue(value);
    }

    /// <summary>Shows a red message in the input box in place of its value for a few seconds</summary>
    private void ShowError(string message)
    {
        if (!errorText)
            errorText = CreateErrorText();

        ErrorMessage = message;
        errorText.text = message;
        errorText.color = UITheme.Colors.error;
        errorText.gameObject.SetActive(true);
        input.textComponent.enabled = false;

        if (errorTimer != null)
            StopCoroutine(errorTimer);
        errorTimer = isActiveAndEnabled ? StartCoroutine(HideErrorLater()) : null;
    }

    private IEnumerator HideErrorLater()
    {
        // Real time, so it still goes while the simulation is paused
        yield return new WaitForSecondsRealtime(ErrorSeconds);
        errorTimer = null;
        HideError();
    }

    /// <summary>Puts the value back in the input box</summary>
    private void HideError()
    {
        if (errorTimer != null)
            StopCoroutine(errorTimer);
        errorTimer = null;
        ErrorMessage = null;

        if (errorText)
            errorText.gameObject.SetActive(false);
        input.textComponent.enabled = true;
    }

    /// <summary>A copy of the input box's text that fills the box, for messages</summary>
    private TMP_Text CreateErrorText()
    {
        TMP_Text text = Instantiate(input.textComponent, input.textComponent.transform.parent);
        text.name = "Error";
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.enableAutoSizing = true;
        text.fontSizeMax = input.textComponent.fontSize;
        text.fontSizeMin = input.textComponent.fontSize * SmallestUnitFit;

        // The input box scrolls its own text, so the copy is pinned to fill the text area instead
        RectTransform rect = text.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return text;
    }

    private void OnDisable()
    {
        // A coroutine stops with the object, so the message would otherwise never go
        HideError();
    }

    private void SetValue(float value)
    {
        field.value = Mathf.Clamp(value, field.min, field.max);
        ShowValue(field.value);
        Changed?.Invoke(index, field);
    }

    private void ShowValue(float value)
    {
        slider.SetValueWithoutNotify(value);
        input.SetTextWithoutNotify(value.ToString("0.##"));
    }

    private void OnDropdownChanged(int value)
    {
        field.selected = value;
        Changed?.Invoke(index, field);
    }

    private void OnToggleChanged(bool isOn)
    {
        field.isOn = isOn;
        Changed?.Invoke(index, field);
    }
}
