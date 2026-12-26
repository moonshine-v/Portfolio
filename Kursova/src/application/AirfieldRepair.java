package application;

import java.io.Serializable;

public class AirfieldRepair implements Serializable {
    private final String name;
    private final String defect;
    private final double area;
    private final double cost;
    private final int days;

    public AirfieldRepair(String name, String defect, double area, double cost, int days) {
        this.name = name;
        this.defect = defect;
        this.area = area;
        this.cost = cost;
        this.days = days;
    }

    public String getName() { return name; }
    public String getDefect() { return defect; }
    public double getArea() { return area; }
    public double getCost() { return cost; }
    public int getDays() { return days; }

    public String toFileString() {
        return name + ";" + defect + ";" + area + ";" + cost + ";" + days;
    }

    public static AirfieldRepair fromFileString(String s) {
        String[] p = s.split(";");
        return new AirfieldRepair(p[0], p[1], Double.parseDouble(p[2]), Double.parseDouble(p[3]), Integer.parseInt(p[4]));
    }
}