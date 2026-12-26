package application;

import javafx.beans.binding.Bindings;
import javafx.beans.property.ReadOnlyObjectWrapper;
import javafx.beans.property.ReadOnlyStringWrapper;
import javafx.collections.transformation.FilteredList;
import javafx.geometry.Insets;
import javafx.geometry.Pos;
import javafx.scene.Node;
import javafx.scene.control.*;
import javafx.scene.control.cell.ProgressBarTableCell;
import javafx.scene.layout.*;
import javafx.util.StringConverter;

import java.time.LocalDate;
import java.util.List;
import java.util.Locale;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

public class TaskManagerController {

    private final TaskManager taskManager;
    private final LogController logController;
    private DashboardController dashboardController;

    private BorderPane rootPane;
    private TableView<RepairTask> taskTable;
    private TextField searchField;
    private TextField replaceField;
    private ComboBox<String> sectorFilter;
    private ComboBox<String> priorityFilter;
    private FilteredList<RepairTask> filteredTasks;

    private ComboBox<String> sectorInput;
    private TextField defectInput;
    private TextField areaInput;
    private DatePicker deadlinePicker;
    private Slider progressSlider;
    private Label progressValueLabel;

    public TaskManagerController(TaskManager taskManager, LogController logController) {
        this.taskManager = taskManager;
        this.logController = logController;
        initializeUI();
    }

    public void setDashboardController(DashboardController dashboardController) {
        this.dashboardController = dashboardController;
    }

    private void initializeUI() {
        rootPane = new BorderPane();
        rootPane.getStyleClass().add("content-pane");
        rootPane.setPadding(new Insets(20));

        VBox topSection = new VBox(15, createToolbar(), new Separator());
        rootPane.setTop(topSection);

        HBox content = new HBox(20);
        content.setAlignment(Pos.TOP_LEFT);

        VBox formPanel = createEntryForm();

        taskTable = new TableView<>();
        taskTable.getStyleClass().add("task-table");
        taskTable.setColumnResizePolicy(TableView.CONSTRAINED_RESIZE_POLICY);
        setupTableColumns();
        configureTableContextMenu();

        filteredTasks = new FilteredList<>(taskManager.getAllTasks(), task -> true);
        taskTable.setItems(filteredTasks);

        VBox tablePanel = new VBox(12, createTableActions(), createTableAppearanceMenu(), createReplacePanel(), taskTable);
        HBox.setHgrow(tablePanel, Priority.ALWAYS);
        VBox.setVgrow(taskTable, Priority.ALWAYS);

        content.getChildren().addAll(formPanel, tablePanel);
        HBox.setHgrow(tablePanel, Priority.ALWAYS);

        rootPane.setCenter(content);

        setupFiltering();
        applyFilters();
    }

    private Node createToolbar() {
        HBox topBar = new HBox(12);
        topBar.setAlignment(Pos.CENTER_LEFT);

        Label title = new Label("РЕЄСТР РЕМОНТНИХ ЗАВДАНЬ");
        title.getStyleClass().add("page-title");

        Region spacer = new Region();
        HBox.setHgrow(spacer, Priority.ALWAYS);

        searchField = new TextField();
        searchField.setPromptText("Пошук за ID / типом дефекту...");
        searchField.setPrefWidth(300);
        searchField.setTooltip(new Tooltip("Пошук завдань за ID або типом дефекту"));

        sectorFilter = new ComboBox<>();
        sectorFilter.getItems().addAll("ALL", "A1", "A2", "B1", "B2");
        sectorFilter.setValue("ALL");

        priorityFilter = new ComboBox<>();
        priorityFilter.getItems().addAll("ALL", "LOW", "NORMAL", "HIGH", "CRITICAL");
        priorityFilter.setValue("ALL");

        topBar.getChildren().addAll(
                title,
                spacer,
                new Label("Сектор:"),
                sectorFilter,
                new Label("Пріоритет:"),
                priorityFilter,
                searchField
        );
        return topBar;
    }

    private VBox createEntryForm() {
        VBox form = new VBox(12);
        form.setPrefWidth(330);
        form.getStyleClass().add("panel-card");
        form.setPadding(new Insets(18));

        Label formTitle = new Label("НОВЕ ЗАВДАННЯ");
        formTitle.getStyleClass().add("section-title");

        sectorInput = new ComboBox<>();
        sectorInput.getItems().addAll("A1", "A2", "B1", "B2");

        defectInput = new TextField();
        defectInput.setPromptText("Тип пошкодження");

        areaInput = new TextField();
        areaInput.setPromptText("Площа, м²");

        deadlinePicker = new DatePicker(LocalDate.now().plusDays(7));
        deadlinePicker.setConverter(new StringConverter<>() {
            @Override
            public String toString(LocalDate object) {
                return object == null ? "" : object.toString();
            }

            @Override
            public LocalDate fromString(String string) {
                return string == null || string.isBlank() ? null : LocalDate.parse(string);
            }
        });

        progressSlider = new Slider(0, 100, 0);
        progressSlider.setShowTickLabels(true);
        progressSlider.setShowTickMarks(true);
        progressSlider.setMajorTickUnit(25);
        progressSlider.setMinorTickCount(4);

        progressValueLabel = new Label();
        progressValueLabel.textProperty().bind(Bindings.createStringBinding(
                () -> "Початковий прогрес: " + (int) progressSlider.getValue() + "%",
                progressSlider.valueProperty()
        ));

        Button addBtn = new Button("ДОДАТИ ЗАВДАННЯ");
        addBtn.getStyleClass().add("accent-button");
        addBtn.setMaxWidth(Double.MAX_VALUE);
        addBtn.setOnAction(e -> handleTaskSubmission());

        Button clearBtn = new Button("ОЧИСТИТИ ФОРМУ");
        clearBtn.getStyleClass().add("secondary-button");
        clearBtn.setMaxWidth(Double.MAX_VALUE);
        clearBtn.setOnAction(e -> clearForm());

        form.getChildren().addAll(
                formTitle,
                new Label("Сектор"),
                sectorInput,
                new Label("Тип дефекту"),
                defectInput,
                new Label("Площа пошкодження"),
                areaInput,
                new Label("Граничний термін"),
                deadlinePicker,
                new Label("Початковий прогрес"),
                progressSlider,
                progressValueLabel,
                addBtn,
                clearBtn
        );

        return form;
    }

    private Node createTableActions() {
        ToolBar actions = new ToolBar();
        actions.getStyleClass().add("task-actions-toolbar");

        Button completeBtn = new Button("ПОЗНАЧИТИ ЯК ВИКОНАНЕ");
        completeBtn.getStyleClass().add("accent-button");
        completeBtn.setOnAction(e -> markSelectedTaskCompleted());
        completeBtn.setTooltip(new Tooltip("Позначити вибране завдання як виконане"));

        Button deleteBtn = new Button("ВИДАЛИТИ");
        deleteBtn.getStyleClass().add("danger-button");
        deleteBtn.setOnAction(e -> deleteSelectedTask());
        deleteBtn.setTooltip(new Tooltip("Видалити вибране ремонтне завдання"));

        Button refreshBtn = new Button("ОНОВИТИ");
        refreshBtn.getStyleClass().add("secondary-button");
        refreshBtn.setOnAction(e -> refreshTaskData());
        refreshBtn.setTooltip(new Tooltip("Оновити таблицю та статистику"));

        actions.getItems().addAll(completeBtn, deleteBtn, new Separator(), refreshBtn);
        return actions;
    }

    private void configureTableContextMenu() {
        ContextMenu contextMenu = new ContextMenu();
        MenuItem completeItem = new MenuItem("Позначити як виконане");
        MenuItem deleteItem = new MenuItem("Видалити завдання");
        MenuItem refreshItem = new MenuItem("Оновити таблицю");
        completeItem.setOnAction(e -> markSelectedTaskCompleted());
        deleteItem.setOnAction(e -> deleteSelectedTask());
        refreshItem.setOnAction(e -> refreshTaskData());
        completeItem.disableProperty().bind(taskTable.getSelectionModel().selectedItemProperty().isNull());
        deleteItem.disableProperty().bind(taskTable.getSelectionModel().selectedItemProperty().isNull());
        contextMenu.getItems().addAll(completeItem, deleteItem, new SeparatorMenuItem(), refreshItem);
        taskTable.setContextMenu(contextMenu);
    }

    private void refreshTaskData() {
        applyFilters();
        taskTable.refresh();
        refreshDashboard();
        logController.log("Таблицю оновлено");
    }

    private Node createTableAppearanceMenu() {
        MenuButton styleMenu = new MenuButton("Стиль тексту: стандартний");
        styleMenu.getStyleClass().add("table-style-menu");

        MenuItem defaultItem = new MenuItem("Стандартний");
        MenuItem greenItem = new MenuItem("Зелений — Consolas");
        MenuItem blueItem = new MenuItem("Блакитний — Arial");
        MenuItem redItem = new MenuItem("Червоний — Times New Roman");

        defaultItem.setOnAction(e -> {
            applyTableTextStyle("");
            styleMenu.setText("Стиль тексту: стандартний");
        });
        greenItem.setOnAction(e -> {
            applyTableTextStyle("text-style-green");
            styleMenu.setText("Стиль тексту: зелений");
        });
        blueItem.setOnAction(e -> {
            applyTableTextStyle("text-style-blue");
            styleMenu.setText("Стиль тексту: блакитний");
        });
        redItem.setOnAction(e -> {
            applyTableTextStyle("text-style-red");
            styleMenu.setText("Стиль тексту: червоний");
        });

        styleMenu.getItems().addAll(defaultItem, greenItem, blueItem, redItem);
        return styleMenu;
    }

    private void applyTableTextStyle(String styleClass) {
        taskTable.getStyleClass().removeAll(
                "text-style-green", "text-style-blue", "text-style-red"
        );
        if (!styleClass.isEmpty()) {
            taskTable.getStyleClass().add(styleClass);
        }
    }

    private void setupTableColumns() {
        TableColumn<RepairTask, Number> idCol = new TableColumn<>("ID");
        idCol.setCellValueFactory(cell -> cell.getValue().idProperty());

        TableColumn<RepairTask, String> sectorCol = new TableColumn<>("СЕКТОР");
        sectorCol.setCellValueFactory(cell -> cell.getValue().sectorProperty());

        TableColumn<RepairTask, String> defectCol = new TableColumn<>("ДЕФЕКТ");
        defectCol.setCellValueFactory(cell -> cell.getValue().defectTypeProperty());

        TableColumn<RepairTask, String> areaCol = new TableColumn<>("ПЛОЩА");
        areaCol.setCellValueFactory(cell -> new ReadOnlyStringWrapper(String.format("%.1f м²", cell.getValue().getArea())));

        TableColumn<RepairTask, Double> progressCol = new TableColumn<>("ПРОГРЕС");
        progressCol.setCellValueFactory(cell -> new ReadOnlyObjectWrapper<>(cell.getValue().getCompletionPercentage()));
        progressCol.setCellFactory(ProgressBarTableCell.forTableColumn());

        TableColumn<RepairTask, String> statusCol = new TableColumn<>("СТАТУС");
        statusCol.setCellValueFactory(cell -> cell.getValue().statusProperty());

        TableColumn<RepairTask, String> priorityCol = new TableColumn<>("ПРІОРИТЕТ");
        priorityCol.setCellValueFactory(cell -> cell.getValue().priorityLevelProperty());

        TableColumn<RepairTask, String> deadlineCol = new TableColumn<>("ТЕРМІН");
        deadlineCol.setCellValueFactory(cell -> new ReadOnlyStringWrapper(cell.getValue().getDeadline().toString()));

        TableColumn<RepairTask, String> budgetCol = new TableColumn<>("ПОТРІБНО");
        budgetCol.setCellValueFactory(cell -> new ReadOnlyStringWrapper("$" + String.format("%,.0f", cell.getValue().getEstimatedBudget())));

        TableColumn<RepairTask, String> allocatedCol = new TableColumn<>("ВИДІЛЕНО");
        allocatedCol.setCellValueFactory(cell -> new ReadOnlyStringWrapper("$" + String.format("%,.0f", cell.getValue().getAllocatedBudget())));

        TableColumn<RepairTask, String> missingCol = new TableColumn<>("НЕ ВИСТАЧАЄ");
        missingCol.setCellValueFactory(cell -> new ReadOnlyStringWrapper("$" + String.format("%,.0f", cell.getValue().getMissingBudget())));

        taskTable.getColumns().addAll(
                idCol, sectorCol, defectCol, areaCol, progressCol,
                statusCol, priorityCol, deadlineCol, budgetCol, allocatedCol, missingCol
        );
    }

    private Node createReplacePanel() {
        HBox panel = new HBox(10);
        panel.setAlignment(Pos.CENTER_LEFT);
        replaceField = new TextField();
        replaceField.setPromptText("Новий текст дефекту");
        replaceField.setTooltip(new Tooltip("Заміна тексту дефекту за поточним пошуковим запитом"));
        HBox.setHgrow(replaceField, Priority.ALWAYS);

        Button searchButton = new Button("ПОШУК");
        searchButton.setOnAction(e -> applyFilters());
        searchButton.setTooltip(new Tooltip("Застосувати поточний пошук"));

        Button replaceButton = new Button("ЗАМІНИТИ");
        replaceButton.getStyleClass().add("secondary-button");
        replaceButton.setOnAction(e -> replaceMatchingDefects());
        replaceButton.setTooltip(new Tooltip("Замінити збіги в назвах дефектів у знайдених рядках"));
        panel.getChildren().addAll(new Label("Заміна в дефектах:"), replaceField, searchButton, replaceButton);
        return panel;
    }

    private void replaceMatchingDefects() {
        String search = searchField.getText().trim();
        String replacement = replaceField.getText().trim();
        if (search.isEmpty() || replacement.isEmpty() || replacement.contains(";")
                || replacement.contains("\n") || replacement.contains("\r")) {
            showWarning("Введіть текст для пошуку та коректний новий текст.");
            return;
        }

        Pattern pattern = Pattern.compile(Pattern.quote(search),
                Pattern.CASE_INSENSITIVE | Pattern.UNICODE_CASE);
        List<RepairTask> matches = filteredTasks.stream()
                .filter(task -> pattern.matcher(task.getDefectType()).find())
                .toList();

        if (matches.isEmpty()) {
            showWarning("Збігів у назвах дефектів не знайдено.");
            return;
        }

        Alert confirmation = new Alert(Alert.AlertType.CONFIRMATION);
        confirmation.setTitle("Підтвердження заміни");
        confirmation.setHeaderText("Замінити текст у знайдених завданнях?");
        confirmation.setContentText("Знайдено завдань: " + matches.size()
                + "\nСтарий текст: " + search + "\nНовий текст: " + replacement);
        if (confirmation.showAndWait().orElse(ButtonType.CANCEL) != ButtonType.OK) {
            return;
        }

        for (RepairTask task : matches) {
            String updated = pattern.matcher(task.getDefectType())
                    .replaceAll(Matcher.quoteReplacement(replacement));
            task.setDefectType(updated);
        }

        searchField.clear();
        replaceField.clear();
        applyFilters();
        taskTable.refresh();
        refreshDashboard();
        logController.log("Замінено текст дефекту в завданнях: " + matches.size());
    }

    private void setupFiltering() {
        searchField.textProperty().addListener((obs, oldValue, newValue) -> applyFilters());
        sectorFilter.valueProperty().addListener((obs, oldValue, newValue) -> applyFilters());
        priorityFilter.valueProperty().addListener((obs, oldValue, newValue) -> applyFilters());
    }

    private void applyFilters() {
        String search = searchField.getText() == null ? "" : searchField.getText().trim().toLowerCase(Locale.ROOT);
        String sector = sectorFilter.getValue() == null ? "ALL" : sectorFilter.getValue();
        String priority = priorityFilter.getValue() == null ? "ALL" : priorityFilter.getValue();

        filteredTasks.setPredicate(task -> {
            boolean matchesSearch =
                    search.isBlank()
                            || String.valueOf(task.getId()).contains(search)
                            || task.getDefectType().toLowerCase(Locale.ROOT).contains(search);

            boolean matchesSector =
                    "ALL".equals(sector) || task.getSector().equalsIgnoreCase(sector);

            boolean matchesPriority =
                    "ALL".equals(priority) || task.getPriorityLevel().equalsIgnoreCase(priority);

            return matchesSearch && matchesSector && matchesPriority;
        });
    }

    private void handleTaskSubmission() {
        try {
            String sector = sectorInput.getValue();
            String defect = defectInput.getText() == null ? "" : defectInput.getText().trim();
            String areaText = areaInput.getText() == null ? "" : areaInput.getText().trim();
            LocalDate deadline = deadlinePicker.getValue();

            if (sector == null || defect.isBlank() || areaText.isBlank() || deadline == null) {
                showWarning("Заповніть усі поля форми.");
                return;
            }

            double area = Double.parseDouble(areaText);
            if (area <= 0) {
                showWarning("Площа повинна бути більшою за 0.");
                return;
            }

            RepairTask task = new RepairTask(
                    sector,
                    defect,
                    area,
                    deadline,
                    (int) progressSlider.getValue()
            );

            taskManager.addTask(task);
            applyFilters();
            refreshDashboard();
            clearForm();
            taskTable.getSelectionModel().select(task);
            logController.log("Створено завдання #" + task.getId() + " [" + task.getSector() + "]");
        } catch (NumberFormatException ex) {
            showWarning("Некоректний формат площі. Введіть число.");
        } catch (Exception ex) {
            showWarning("Не вдалося додати завдання: " + ex.getMessage());
        }
    }

    private void deleteSelectedTask() {
        RepairTask selected = taskTable.getSelectionModel().getSelectedItem();
        if (selected == null) {
            showWarning("Оберіть завдання для видалення.");
            return;
        }

        taskManager.removeTask(selected);
        taskTable.refresh();
        refreshDashboard();
        applyFilters();
        logController.log("Завдання видалено: #" + selected.getId());
    }

    private void markSelectedTaskCompleted() {
        RepairTask selected = taskTable.getSelectionModel().getSelectedItem();
        if (selected == null) {
            showWarning("Оберіть завдання для оновлення.");
            return;
        }

        selected.markCompleted();
        taskTable.refresh();
        refreshDashboard();
        logController.log("Завдання завершено: #" + selected.getId());
    }

    public void refreshTable() {
        applyFilters();
        taskTable.refresh();
    }

    private void refreshDashboard() {
        if (dashboardController != null) {
            dashboardController.refresh();
        }
    }

    private void clearForm() {
        sectorInput.setValue(null);
        defectInput.clear();
        areaInput.clear();
        deadlinePicker.setValue(LocalDate.now().plusDays(7));
        progressSlider.setValue(0);
    }

    private void showWarning(String message) {
        logController.log("ПОПЕРЕДЖЕННЯ: " + message);
        Alert alert = new Alert(Alert.AlertType.WARNING);
        alert.setTitle("Попередження");
        alert.setHeaderText("Перевірте введені дані");
        alert.setContentText(message);
        alert.showAndWait();
    }

    public Node getView() {
        return rootPane;
    }
}