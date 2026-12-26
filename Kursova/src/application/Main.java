package application;

import javafx.animation.FadeTransition;
import javafx.application.Application;
import javafx.application.Platform;
import javafx.geometry.Insets;
import javafx.geometry.Pos;
import javafx.scene.Node;
import javafx.scene.Parent;
import javafx.scene.Scene;
import javafx.scene.control.*;
import javafx.scene.effect.DropShadow;
import javafx.scene.layout.*;
import javafx.scene.paint.Color;
import javafx.scene.text.Font;
import javafx.scene.text.FontWeight;
import javafx.stage.Stage;
import javafx.util.Duration;

import java.io.IOException;
import java.net.URL;
import java.time.LocalDateTime;
import java.time.format.DateTimeFormatter;
import java.util.Optional;
import java.util.concurrent.Executors;
import java.util.concurrent.ScheduledExecutorService;
import java.util.concurrent.TimeUnit;

public class Main extends Application {

    private static final String APP_TITLE = "AIRFIELD RUNWAY CONTROL UNIT";
    private static final String STYLE_PATH = "style.css";
    private static final double WINDOW_WIDTH = 1600;
    private static final double WINDOW_HEIGHT = 900;
    private static final Duration ANIMATION_DURATION = Duration.millis(260);

    private TaskManager taskManager;
    private LogController logController;
    private DashboardController dashboardController;
    private TaskManagerController taskManagerController;
    private MapController mapController;
    private ReportsController reportsController;

    private StackPane contentArea;
    private VBox sideMenu;
    private Label statusLabel;
    private Label timeLabel;
    private Label liveStatsLabel;
    private ScheduledExecutorService scheduler;

    public static void main(String[] args) {
        launch(args);
    }

    @Override
    public void start(Stage primaryStage) {
        taskManager = new TaskManager();
        logController = new LogController();

        loadSavedData();

        dashboardController = new DashboardController(taskManager, logController);
        taskManagerController = new TaskManagerController(taskManager, logController);
        mapController = new MapController(taskManager, logController);
        reportsController = new ReportsController(taskManager, logController);

        taskManagerController.setDashboardController(dashboardController);

        BorderPane root = new BorderPane();
        applyStyles(root);

        root.setTop(createHeader());
        root.setLeft(createSideMenu());
        root.setCenter(createContentArea());
        root.setBottom(new VBox(logController.createPanel(), createStatusBar()));

        Scene scene = new Scene(root, WINDOW_WIDTH, WINDOW_HEIGHT);
        primaryStage.setTitle(APP_TITLE);
        primaryStage.setScene(scene);
        primaryStage.setMinWidth(1280);
        primaryStage.setMinHeight(760);

        primaryStage.setOnCloseRequest(event -> saveBeforeExit());

        primaryStage.show();

        refreshGlobalStatus();
        startClock();
        startAutomaticProgressUpdates();
        applyAnimations();

        logController.log("Систему ініціалізовано");
    }

    private void applyStyles(Parent root) {
        URL stylesheetUrl = getClass().getResource(STYLE_PATH);
        if (stylesheetUrl != null) {
            root.getStylesheets().add(stylesheetUrl.toExternalForm());
        }
    }

    private void loadSavedData() {
        try {
            taskManager.loadFromFile();
        } catch (IOException ex) {
            System.err.println("Failed to load saved data: " + ex.getMessage());
        }
    }

    private void saveBeforeExit() {
        try {
            taskManager.saveToFile();
        } catch (IOException ex) {
            System.err.println("Failed to save data: " + ex.getMessage());
        }
    }

    private Node createHeader() {
        HBox header = new HBox(15);
        header.setPadding(new Insets(12, 20, 12, 20));
        header.setAlignment(Pos.CENTER_LEFT);
        header.getStyleClass().add("app-header");

        Label logo = new Label("✈");
        logo.setFont(Font.font("Consolas", FontWeight.BOLD, 30));
        logo.setTextFill(Color.CYAN);

        VBox titleBox = new VBox(2);
        Label title = new Label("AIRFIELD RUNWAY CONTROL UNIT");
        title.setFont(Font.font("Consolas", FontWeight.BOLD, 24));
        title.setTextFill(Color.web("#e0f7ff"));

        Label subtitle = new Label("TACTICAL MAINTENANCE & DEFECT MONITORING");
        subtitle.getStyleClass().add("header-subtitle");

        titleBox.getChildren().addAll(title, subtitle);

        Region spacer = new Region();
        HBox.setHgrow(spacer, Priority.ALWAYS);

        liveStatsLabel = new Label("SYSTEM ONLINE");
        liveStatsLabel.getStyleClass().add("header-live");

        header.getChildren().addAll(logo, titleBox, spacer, liveStatsLabel);
        return header;
    }

    private Node createSideMenu() {
        VBox menu = new VBox(15);
        menu.setPadding(new Insets(24, 14, 24, 14));
        menu.setPrefWidth(260);
        menu.getStyleClass().add("side-menu");

        Label menuTitle = new Label("НАВІГАЦІЯ");
        menuTitle.getStyleClass().add("menu-title");

        ToggleGroup group = new ToggleGroup();

        ToggleButton dashboardBtn = createNavButton("📊 ДАШБОРД", group, dashboardController.getView());
        ToggleButton tasksBtn = createNavButton("📋 УПРАВЛІННЯ ЗАДАЧАМИ", group, taskManagerController.getView());
        ToggleButton mapBtn = createNavButton("🗺 КАРТА СЕКТОРІВ", group, mapController.getView());
        ToggleButton reportsBtn = createNavButton("📄 ЗВІТИ", group, reportsController.getView());

        dashboardBtn.setSelected(true);

        Separator separator = new Separator();

        VBox systemBox = new VBox(8);
        systemBox.getStyleClass().add("panel-card");
        systemBox.setPadding(new Insets(12));

        Label statusTitle = new Label("СИСТЕМНИЙ СТАН");
        statusTitle.getStyleClass().add("section-title");

        Label statusValue = new Label("MONITORING ACTIVE");
        statusValue.getStyleClass().add("system-ok");

        Button saveBtn = new Button("ЗБЕРЕГТИ ДАНІ");
        saveBtn.getStyleClass().add("secondary-button");
        saveBtn.setMaxWidth(Double.MAX_VALUE);
        saveBtn.setOnAction(e -> {
            saveBeforeExit();
            logController.log("Дані збережено вручну");
            statusLabel.setText("Дані збережено");
        });

        Button exitBtn = new Button("🚪 ВИХІД");
        exitBtn.getStyleClass().add("danger-button");
        exitBtn.setMaxWidth(Double.MAX_VALUE);
        exitBtn.setOnAction(e -> {
            Alert alert = new Alert(Alert.AlertType.CONFIRMATION);
            alert.setTitle("Підтвердження");
            alert.setHeaderText("Завершення роботи");
            alert.setContentText("Зберегти дані та вийти?");
            Optional<ButtonType> result = alert.showAndWait();
            if (result.isPresent() && result.get() == ButtonType.OK) {
                saveBeforeExit();
                Platform.exit();
            }
        });

        systemBox.getChildren().addAll(statusTitle, statusValue, saveBtn, exitBtn);

        VBox spacer = new VBox();
        VBox.setVgrow(spacer, Priority.ALWAYS);

        menu.getChildren().addAll(menuTitle, dashboardBtn, tasksBtn, mapBtn, reportsBtn, separator, spacer, systemBox);
        sideMenu = menu;
        return menu;
    }

    private ToggleButton createNavButton(String text, ToggleGroup group, Node targetView) {
        ToggleButton button = new ToggleButton(text);
        button.setToggleGroup(group);
        button.getStyleClass().add("nav-button");
        button.setMaxWidth(Double.MAX_VALUE);
        button.setAlignment(Pos.CENTER_LEFT);
        button.setOnAction(e -> switchContent(targetView));
        return button;
    }

    private Node createContentArea() {
        contentArea = new StackPane(dashboardController.getView());
        contentArea.getStyleClass().add("content-host");
        return contentArea;
    }

    private Node createStatusBar() {
        HBox bar = new HBox(15);
        bar.setPadding(new Insets(6, 15, 6, 15));
        bar.setAlignment(Pos.CENTER_LEFT);
        bar.getStyleClass().add("status-bar");

        statusLabel = new Label("Готово до роботи");
        statusLabel.getStyleClass().add("status-label");

        Region spacer = new Region();
        HBox.setHgrow(spacer, Priority.ALWAYS);

        timeLabel = new Label();
        timeLabel.getStyleClass().add("time-label");

        bar.getChildren().addAll(statusLabel, spacer, timeLabel);
        return bar;
    }

    private void switchContent(Node newContent) {
        FadeTransition fadeOut = new FadeTransition(ANIMATION_DURATION, contentArea);
        fadeOut.setFromValue(1.0);
        fadeOut.setToValue(0.15);
        fadeOut.setOnFinished(event -> {
            contentArea.getChildren().setAll(newContent);
            FadeTransition fadeIn = new FadeTransition(ANIMATION_DURATION, contentArea);
            fadeIn.setFromValue(0.15);
            fadeIn.setToValue(1.0);
            fadeIn.play();
        });
        fadeOut.play();
    }

    private void applyAnimations() {
        FadeTransition menuFade = new FadeTransition(Duration.millis(900), sideMenu);
        menuFade.setFromValue(0.0);
        menuFade.setToValue(1.0);
        menuFade.play();

        DropShadow shadow = new DropShadow();
        shadow.setColor(Color.web("#00d2ff"));
        shadow.setRadius(12);
        shadow.setSpread(0.15);
        contentArea.setEffect(shadow);
    }

    private void startClock() {
        DateTimeFormatter formatter = DateTimeFormatter.ofPattern("HH:mm:ss   dd.MM.yyyy");
        scheduler = Executors.newScheduledThreadPool(2);
        scheduler.scheduleAtFixedRate(
                () -> Platform.runLater(() -> timeLabel.setText(LocalDateTime.now().format(formatter))),
                0,
                1,
                TimeUnit.SECONDS
        );
    }

    private void startAutomaticProgressUpdates() {
        scheduler.scheduleAtFixedRate(
                () -> Platform.runLater(() -> {
                    taskManager.advanceTasksAutomatically();
                    dashboardController.refresh();
                    taskManagerController.refreshTable();
                    refreshGlobalStatus();
                    saveBeforeExit();
                    logController.log("Автоматичне оновлення прогресу виконано");
                }),
                2,
                2,
                TimeUnit.MINUTES
        );
    }

    private void refreshGlobalStatus() {
        dashboardController.refresh();
        liveStatsLabel.setText(
                "ONLINE | TASKS: " + taskManager.getTotalTasks()
                        + " | CRITICAL: " + taskManager.getCriticalTasks()
                        + " | RISK: " + taskManager.getBudgetRiskTasks()
        );
        statusLabel.setText("Активних задач: " + taskManager.getActiveTasks());
    }

    @Override
    public void stop() throws Exception {
        saveBeforeExit();
        if (scheduler != null) {
            scheduler.shutdownNow();
        }
        super.stop();
    }
}